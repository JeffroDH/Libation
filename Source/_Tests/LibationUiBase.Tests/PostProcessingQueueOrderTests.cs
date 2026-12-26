using DataLayer;
using Dinah.Core.ErrorHandling;
using FileLiberator;
using LibationFileManager;
using LibationUiBase.ProcessQueue;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace LibationUiBase.Tests;

/// <summary>
/// After a successful download the GUI queue must run the post-processing script before
/// Audiobookshelf upload, and a failing script must not skip the upload or change status.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PostProcessingQueueOrderTests
{
	private string tempDir = "";
	private string booksDir = "";
	private string scriptsDir = "";

	[TestInitialize]
	public void Initialize()
	{
		SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

		tempDir = Path.Combine(Path.GetTempPath(), "LibationPostProcessQueueTests", Path.GetRandomFileName());
		booksDir = Path.Combine(tempDir, "Books");
		scriptsDir = Directory.CreateDirectory(Path.Combine(tempDir, "scripts")).FullName;
		Directory.CreateDirectory(booksDir);

		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempDir);
		var config = Configuration.CreateMockInstance();
		config.Books = booksDir;
		config.InProgress = Path.Combine(tempDir, "InProgress");
		AudibleUtilities.AudibleApiStorage.EnsureAccountsSettingsFileExists();
		AudibleFileStorage.Audio.Refresh();
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);
		AudibleFileStorage.ReleaseDecryptScratchDirectories();

		try { Directory.Delete(tempDir, recursive: true); }
		catch (IOException) { }
	}

	[TestMethod]
	public async Task Script_runs_before_audiobookshelf_upload()
	{
		var libraryBook = LiberatedBook("B0ORDER0001", "Queue Order");
		var bookDir = WriteBookFiles(libraryBook);
		var orderFile = Path.Combine(scriptsDir, "order.txt");
		Configuration.Instance.PostProcessingScript = WriteMarkerScript(orderFile, "script");

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		ConfigureAudiobookshelf(port);

		var uploadSawScript = false;
		var serverTask = ServeAbsAsync(listener, () =>
		{
			uploadSawScript = File.Exists(orderFile) && File.ReadAllText(orderFile).Contains("script", StringComparison.Ordinal);
			File.AppendAllText(orderFile, "upload\n");
		});

		try
		{
			var viewModel = CreateQueueItem(libraryBook);
			var result = await viewModel.ProcessOneAsync();

			Assert.AreEqual(ProcessBookResult.Success, result);
			Assert.IsTrue(uploadSawScript, "upload started before the post-processing script finished");
			CollectionAssert.AreEqual(new[] { "script", "upload" }, File.ReadAllLines(orderFile));
			Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
			Assert.IsTrue(Directory.Exists(bookDir));
		}
		finally
		{
			listener.Stop();
			await serverTask;
		}
	}

	[TestMethod]
	public async Task Failing_script_does_not_skip_upload_or_change_status()
	{
		var libraryBook = LiberatedBook("B0ORDER0002", "Failing Script");
		WriteBookFiles(libraryBook);
		Configuration.Instance.PostProcessingScript = WriteExitScript(2);

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		ConfigureAudiobookshelf(port);

		var uploaded = false;
		var serverTask = ServeAbsAsync(listener, () => uploaded = true);

		try
		{
			var viewModel = CreateQueueItem(libraryBook);
			var result = await viewModel.ProcessOneAsync();

			Assert.AreEqual(ProcessBookResult.Success, result);
			Assert.IsTrue(uploaded, "a failing script skipped the Audiobookshelf upload");
			Assert.AreEqual(LiberatedStatus.Liberated, libraryBook.Book.UserDefinedItem.BookStatus);
		}
		finally
		{
			listener.Stop();
			await serverTask;
		}
	}

	private ProcessBookViewModel CreateQueueItem(LibraryBook libraryBook)
	{
		var viewModel = new ProcessBookViewModel(libraryBook, Configuration.Instance)
		{
			CountSuccessfulStepAsDownloadForTests = true
		};
		viewModel.EnqueueProcessableForTests(new SuccessfulStep { Configuration = Configuration.Instance });
		viewModel.EnqueueProcessableForTests(UploadToAudiobookshelf.Create(Configuration.Instance));
		return viewModel;
	}

	private static void ConfigureAudiobookshelf(int port)
	{
		var config = Configuration.Instance;
		config.AudiobookshelfEnabled = true;
		config.AudiobookshelfServerUrl = $"http://127.0.0.1:{port}";
		config.AudiobookshelfApiToken = "test-token";
		config.AudiobookshelfLibraryId = "test-library-id";
		config.AudiobookshelfFolderId = "test-folder-id";
	}

	private static LibraryBook LiberatedBook(string asin, string title)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), title, null, null, 1, ContentType.Product, [contributor], [contributor], "us");
		book.UserDefinedItem.BookStatus = LiberatedStatus.Liberated;
		return new LibraryBook(book, new DateTime(2026, 8, 10), "account");
	}

	private string WriteBookFiles(LibraryBook libraryBook)
	{
		var bookDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
		Directory.CreateDirectory(bookDir);
		var audioPath = Path.Combine(bookDir, $"book [{libraryBook.Book.AudibleProductId}].m4b");
		File.WriteAllText(audioPath, "audio");
		FilePathCache.Insert(libraryBook.Book.AudibleProductId, audioPath);
		AudibleFileStorage.Audio.Refresh();
		return bookDir;
	}

	private string WriteMarkerScript(string outputFile, string line)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "marker.cmd");
			File.WriteAllText(path, $"@echo off\r\necho {line}> \"{outputFile}\"\r\n");
			return path;
		}

		var script = Path.Combine(scriptsDir, "marker.sh");
		File.WriteAllText(script, $"#!/bin/sh\nprintf '%s\\n' '{line}' > \"{outputFile}\"\n");
		MakeExecutable(script);
		return script;
	}

	private string WriteExitScript(int exitCode)
	{
		if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
		{
			var path = Path.Combine(scriptsDir, "fail.cmd");
			File.WriteAllText(path, $"@echo off\r\nexit /b {exitCode}\r\n");
			return path;
		}

		var script = Path.Combine(scriptsDir, "fail.sh");
		File.WriteAllText(script, $"#!/bin/sh\nexit {exitCode}\n");
		MakeExecutable(script);
		return script;
	}

	private static void MakeExecutable(string path)
	{
		if (OperatingSystem.IsWindows())
			return;

		File.SetUnixFileMode(path,
			UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
			UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
			UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
	}

	private static async Task ServeAbsAsync(TcpListener listener, Action onUpload)
	{
		try
		{
			while (true)
			{
				using var client = await listener.AcceptTcpClientAsync();
				using var stream = client.GetStream();
				var request = await ReadHttpRequestAsync(stream);
				if (request.Contains("POST /api/upload", StringComparison.OrdinalIgnoreCase)
					|| request.Contains("POST /api/upload", StringComparison.Ordinal))
				{
					onUpload();
					await WriteResponseAsync(stream, 200, "OK");
				}
				else
				{
					await WriteResponseAsync(stream, 200, """{"book":[]}""");
				}
			}
		}
		catch (ObjectDisposedException) { }
		catch (SocketException) { }
		catch (InvalidOperationException) { }
	}

	private static async Task<string> ReadHttpRequestAsync(NetworkStream stream)
	{
		var buffer = new byte[8192];
		var read = await stream.ReadAsync(buffer);
		var header = Encoding.ASCII.GetString(buffer, 0, read);
		var headerEnd = header.IndexOf("\r\n\r\n", StringComparison.Ordinal);
		if (headerEnd < 0)
			return header;

		var contentLength = 0;
		foreach (var line in header.Split("\r\n"))
		{
			if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
				&& int.TryParse(line["Content-Length:".Length..].Trim(), out var length))
			{
				contentLength = length;
			}
		}

		var bodyAlreadyRead = read - (headerEnd + 4);
		while (bodyAlreadyRead < contentLength)
		{
			var more = await stream.ReadAsync(buffer);
			if (more == 0)
				break;
			bodyAlreadyRead += more;
		}

		return header;
	}

	private static async Task WriteResponseAsync(NetworkStream stream, int status, string body)
	{
		var payload = Encoding.UTF8.GetBytes(body);
		var header = Encoding.ASCII.GetBytes(
			$"HTTP/1.1 {status} OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
		await stream.WriteAsync(header);
		await stream.WriteAsync(payload);
	}

	private sealed class SuccessfulStep : Processable
	{
		public override string Name => "Test download";
		public override bool Validate(LibraryBook libraryBook) => true;
		public override Task<StatusHandler> ProcessAsync(LibraryBook libraryBook)
			=> Task.FromResult(new StatusHandler());
	}
}
