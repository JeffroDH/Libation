using AudibleUtilities;
using DataLayer;
using LibationFileManager;
using LibationUiBase.Forms;
using LibationUiBase.ProcessQueue;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LibationUiBase.Tests;

/// <summary>
/// The queueing side of the GUI "Upload to Audiobookshelf" entry: settings are checked with an actionable
/// dialog, only downloaded books are queued, and the queue loop is replaced by a fake so nothing touches
/// the network or the disk.
/// </summary>
[TestClass]
[DoNotParallelize]
public class QueueUploadToAudiobookshelfTests
{
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

	private string tempDir = "";
	private List<(string Message, string Caption)> Dialogs { get; } = [];

	/// <summary>Like on a UI thread, this is still the current context after an await.</summary>
	private sealed class QueueSynchronizationContext : SynchronizationContext
	{
		public override void Post(SendOrPostCallback d, object? state)
			=> base.Post(s =>
			{
				SetSynchronizationContext(this);
				d(s);
			}, state);
	}

	[TestInitialize]
	public void Initialize()
	{
		// ProcessQueueViewModel raises property changes through the current SynchronizationContext.
		SynchronizationContext.SetSynchronizationContext(new QueueSynchronizationContext());

		tempDir = Path.Combine(Path.GetTempPath(), "LibationQueueUploadTests", Path.GetRandomFileName());
		Directory.CreateDirectory(tempDir);

		// The uploader reads account settings from Libation's files directory. Point that at our temp
		// directory: the default location may not exist on a fresh CI profile (Windows).
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempDir);
		var config = Configuration.CreateMockInstance();
		config.Books = Path.Combine(tempDir, "Books");
		config.InProgress = Path.Combine(tempDir, "InProgress");
		// Upload cover-art naming reads account nicknames, even when no cover exists.
		AudibleApiStorage.EnsureAccountsSettingsFileExists();

		MessageBoxBase.ShowAsyncImpl = (_, message, caption, _, _, _, _) =>
		{
			Dialogs.Add((message, caption));
			return Task.FromResult(DialogResult.OK);
		};
	}

	[TestCleanup]
	public void Cleanup()
	{
		MessageBoxBase.ShowAsyncImpl = null!;
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);

		// QueueUploadToAudiobookshelfAsync checks DecryptInProgressDirectory, which holds its .owner.lock open.
		AudibleFileStorage.ReleaseDecryptScratchDirectories();

		if (Directory.Exists(tempDir))
			Directory.Delete(tempDir, recursive: true);
	}

	private static LibraryBook Book(string asin, LiberatedStatus status)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, null, null, 1, ContentType.Product, [contributor], [contributor], "us");
		book.UserDefinedItem.BookStatus = status;
		return new LibraryBook(book, new DateTime(2026, 8, 10), "account");
	}

	private static void ConfigureAudiobookshelf(Configuration config)
	{
		config.AudiobookshelfEnabled = true;
		config.AudiobookshelfServerUrl = "http://localhost:13378";
		config.AudiobookshelfApiToken = "test-token";
		config.AudiobookshelfLibraryId = "test-library-id";
		config.AudiobookshelfFolderId = "test-folder-id";
	}

	private static async Task WaitForQueueAsync(ProcessQueueViewModel queue)
	{
		var runner = queue.QueueRunner;
		Assert.IsNotNull(runner, "The queue loop never started.");
		var finished = await Task.WhenAny(runner, Task.Delay(Patience));
		Assert.AreSame(runner, finished, $"The queue loop did not finish within {Patience.TotalSeconds}s.");
		await runner;
	}

	[TestMethod]
	public async Task upload_reports_missing_settings_instead_of_queueing()
	{
		var queue = new ProcessQueueViewModel();

		var queued = await queue.QueueUploadToAudiobookshelfAsync([Book("B0LIB00001", LiberatedStatus.Liberated)]);

		Assert.IsFalse(queued);
		Assert.AreEqual(0, queue.Queue.Count);
		Assert.AreEqual(1, Dialogs.Count);
		Assert.AreEqual("Audiobookshelf not configured", Dialogs[0].Caption);
		StringAssert.Contains(Dialogs[0].Message, "Audiobookshelf upload is turned off.");
		StringAssert.Contains(Dialogs[0].Message, "Server URL is not set.");
		StringAssert.Contains(Dialogs[0].Message, "API token is not set.");
		StringAssert.Contains(Dialogs[0].Message, "No library is selected.");
		StringAssert.Contains(Dialogs[0].Message, "No folder is selected.");
		StringAssert.Contains(Dialogs[0].Message, "Settings -> Audiobookshelf");
	}

	[TestMethod]
	public async Task upload_lists_only_the_settings_that_are_missing()
	{
		var config = Configuration.Instance;
		config.AudiobookshelfEnabled = true;
		config.AudiobookshelfServerUrl = "http://localhost:13378";
		config.AudiobookshelfApiToken = "test-token";

		var queue = new ProcessQueueViewModel();
		var queued = await queue.QueueUploadToAudiobookshelfAsync([Book("B0LIB00001", LiberatedStatus.Liberated)]);

		Assert.IsFalse(queued);
		Assert.AreEqual(0, queue.Queue.Count);
		Assert.AreEqual(1, Dialogs.Count);
		StringAssert.Contains(Dialogs[0].Message, "No library is selected.");
		StringAssert.Contains(Dialogs[0].Message, "No folder is selected.");
		Assert.IsFalse(Dialogs[0].Message.Contains("Server URL is not set", StringComparison.Ordinal));
		Assert.IsFalse(Dialogs[0].Message.Contains("API token is not set", StringComparison.Ordinal));
	}

	[TestMethod]
	public async Task upload_explains_when_no_selected_book_is_downloaded()
	{
		ConfigureAudiobookshelf(Configuration.Instance);
		var queue = new ProcessQueueViewModel();

		var queued = await queue.QueueUploadToAudiobookshelfAsync(
			[Book("B0NOTLIB01", LiberatedStatus.NotLiberated), Book("B0ERROR001", LiberatedStatus.Error)]);

		Assert.IsFalse(queued);
		Assert.AreEqual(0, queue.Queue.Count);
		Assert.AreEqual(1, Dialogs.Count);
		Assert.AreEqual("Nothing to upload", Dialogs[0].Caption);
		StringAssert.Contains(Dialogs[0].Message, "None of the selected books are marked as downloaded");
	}

	[TestMethod]
	public async Task upload_skips_a_book_that_is_already_queued()
	{
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		var book = Book("B0QUEUED01", LiberatedStatus.Liberated);
		var queue = new ProcessQueueViewModel();
		queue.Queue.Enqueue([new ProcessBookViewModel(book, config)]);

		var queued = await queue.QueueUploadToAudiobookshelfAsync([book]);

		Assert.IsFalse(queued);
		Assert.AreEqual(1, queue.Queue.Count);
		Assert.AreEqual(1, Dialogs.Count);
		Assert.AreEqual("Nothing to upload", Dialogs[0].Caption);
		StringAssert.Contains(Dialogs[0].Message, "already in the queue");
	}

	[TestMethod]
	public async Task upload_does_not_call_a_book_waiting_for_mp3_conversion_already_in_the_upload_queue()
	{
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		var book = Book("B0MP3WAIT1", LiberatedStatus.Liberated);
		var queue = new ProcessQueueViewModel();
		queue.Queue.Enqueue([new ProcessBookViewModel(book, config).AddConvertToMp3()]);

		var queued = await queue.QueueUploadToAudiobookshelfAsync([book]);

		Assert.IsFalse(queued);
		Assert.AreEqual(1, queue.Queue.Count);
		Assert.AreEqual(1, Dialogs.Count);
		StringAssert.Contains(Dialogs[0].Message, "already in the queue");
		Assert.IsFalse(Dialogs[0].Message.Contains("upload queue", StringComparison.Ordinal));
	}

	[TestMethod]
	public async Task upload_queues_only_downloaded_books_once_each()
	{
		ConfigureAudiobookshelf(Configuration.Instance);
		var queue = new ProcessQueueViewModel();
		var handled = new List<string>();
		queue.ProcessBookHandler = book =>
		{
			handled.Add(book.LibraryBook.Book.AudibleProductId);
			book.Result = ProcessBookResult.Success;
			book.Status = ProcessBookStatus.Completed;
			return Task.FromResult(ProcessBookResult.Success);
		};

		var liberated = Book("B0LIB00001", LiberatedStatus.Liberated);
		var queued = await queue.QueueUploadToAudiobookshelfAsync(
		[
			liberated,
			liberated,
			Book("B0NOTLIB01", LiberatedStatus.NotLiberated),
			Book("B0ERROR001", LiberatedStatus.Error),
			Book("B0LIB00002", LiberatedStatus.Liberated),
		]);

		Assert.IsTrue(queued);
		Assert.AreEqual(0, Dialogs.Count);
		await WaitForQueueAsync(queue);

		CollectionAssert.AreEqual(new[] { "B0LIB00001", "B0LIB00002" }, handled);
		Assert.AreEqual(2, queue.Queue.Completed.Count);
	}

	[TestMethod]
	public async Task a_finished_upload_can_be_queued_again()
	{
		ConfigureAudiobookshelf(Configuration.Instance);
		var book = Book("B0RETRY001", LiberatedStatus.Liberated);
		var handled = new List<string>();
		var queue = new ProcessQueueViewModel();
		queue.ProcessBookHandler = bookVm =>
		{
			handled.Add(bookVm.LibraryBook.Book.AudibleProductId);
			bookVm.Result = ProcessBookResult.Success;
			bookVm.Status = ProcessBookStatus.Completed;
			return Task.FromResult(ProcessBookResult.Success);
		};

		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([book]));
		await WaitForQueueAsync(queue);
		Assert.AreEqual(1, queue.Queue.Completed.Count);

		// Upload failures are soft and still end as Finished, so a finished row must not block a retry.
		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([book]));
		await WaitForQueueAsync(queue);

		Assert.AreEqual(2, handled.Count);
		Assert.AreEqual(1, queue.Queue.Count);
	}

	private static void CreateDownloadedAudio(Configuration config, string asin)
	{
		var booksDirectory = config.Books?.Path ?? throw new InvalidOperationException("Books is not configured.");
		Directory.CreateDirectory(booksDirectory);
		var audioPath = Path.Combine(booksDirectory, asin + ".m4b");
		File.WriteAllBytes(audioPath, new byte[4096]);

		// Record the file the way a downloaded book is recorded, and refresh the directory scan too.
		FilePathCache.Insert(asin, audioPath);
		AudibleFileStorage.Audio.Refresh();
	}

	[TestMethod]
	public async Task failed_upload_shows_its_real_result_and_counts_as_an_error()
	{
		using var server = FakeAudiobookshelfServer.Start(UploadServerBehavior.Fail);
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		config.AudiobookshelfServerUrl = server.Url;
		CreateDownloadedAudio(config, "B0FAIL0001");
		var book = Book("B0FAIL0001", LiberatedStatus.Liberated);

		var queue = new ProcessQueueViewModel();
		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([book]));
		await WaitForQueueAsync(queue);

		var row = queue.Queue.Completed.Single();
		Assert.AreEqual(ProcessBookResult.UploadFailed, row.Result);
		Assert.AreEqual(ProcessBookStatus.Failed, row.Status);
		Assert.AreEqual("Upload failed", row.StatusText);
		Assert.AreEqual(1, queue.ErrorCount);
		Assert.AreEqual(0, queue.CompletedCount);
	}

	[TestMethod]
	public async Task upload_without_audio_files_on_disk_shows_no_files_found_and_counts_as_an_error()
	{
		using var server = FakeAudiobookshelfServer.Start(UploadServerBehavior.Succeed);
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		config.AudiobookshelfServerUrl = server.Url;
		var book = Book("B0NOFILE01", LiberatedStatus.Liberated);

		var queue = new ProcessQueueViewModel();
		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([book]));
		await WaitForQueueAsync(queue);

		var row = queue.Queue.Completed.Single();
		Assert.AreEqual(ProcessBookResult.UploadNoFilesFound, row.Result);
		Assert.AreEqual(ProcessBookStatus.Failed, row.Status);
		Assert.AreEqual("No audio files to upload", row.StatusText);
		Assert.AreEqual(1, queue.ErrorCount);
		Assert.AreEqual(0, queue.CompletedCount);
	}

	[TestMethod]
	public async Task cancel_all_stops_a_running_upload_and_marks_it_cancelled()
	{
		using var server = FakeAudiobookshelfServer.Start(UploadServerBehavior.Hold);
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		config.AudiobookshelfServerUrl = server.Url;
		CreateDownloadedAudio(config, "B0CANCEL01");
		var book = Book("B0CANCEL01", LiberatedStatus.Liberated);

		var queue = new ProcessQueueViewModel();
		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([book]));
		var reachedServer = await Task.WhenAny(server.UploadStarted.Task, Task.Delay(Patience));
		Assert.AreSame(server.UploadStarted.Task, reachedServer, "The upload never reached the server.");

		await queue.CancelAllAsync();
		await WaitForQueueAsync(queue);

		var row = queue.Queue.Completed.Single();
		Assert.AreEqual(ProcessBookResult.Cancelled, row.Result);
		Assert.AreEqual(ProcessBookStatus.Cancelled, row.Status);
		Assert.AreEqual("Cancelled", row.StatusText);
		Assert.AreEqual(0, queue.ErrorCount);
	}

	[TestMethod]
	public async Task finished_uploads_do_not_block_later_batch_mp3_conversion()
	{
		using var server = FakeAudiobookshelfServer.Start(UploadServerBehavior.Succeed);
		var config = Configuration.Instance;
		ConfigureAudiobookshelf(config);
		config.AudiobookshelfServerUrl = server.Url;
		CreateDownloadedAudio(config, "B0AFTER001");
		CreateDownloadedAudio(config, "B0AFTER002");
		var first = Book("B0AFTER001", LiberatedStatus.Liberated);
		var second = Book("B0AFTER002", LiberatedStatus.Liberated);

		var queue = new ProcessQueueViewModel();
		Assert.IsTrue(await queue.QueueUploadToAudiobookshelfAsync([first, second]));
		await WaitForQueueAsync(queue);
		Assert.AreEqual(2, queue.Queue.Completed.Count);
		Assert.IsTrue(queue.Queue.Completed.All(row => row.Result is ProcessBookResult.Success),
			$"Rows: {string.Join("; ", queue.Queue.Completed.Select(row => $"{row.LibraryBook.Book.AudibleProductId}={row.Result} ({row.StatusText})"))}. Server errors: {string.Join("; ", server.Errors)}");

		var converted = new List<string>();
		queue.ProcessBookHandler = row =>
		{
			converted.Add(row.LibraryBook.Book.AudibleProductId);
			row.Result = ProcessBookResult.Success;
			row.Status = ProcessBookStatus.Completed;
			return Task.FromResult(ProcessBookResult.Success);
		};

		Assert.IsTrue(await queue.QueueConvertToMp3Async([first, second]));
		await WaitForQueueAsync(queue);

		CollectionAssert.AreEquivalent(new[] { "B0AFTER001", "B0AFTER002" }, converted);
		Assert.AreEqual(2, queue.Queue.Completed.Count);
		Assert.IsTrue(queue.Queue.Completed.All(row => row.Result is ProcessBookResult.Success));
	}

	private enum UploadServerBehavior
	{
		Succeed,
		Fail,
		/// <summary>Accepts the upload request and waits until the test/queue cancellation ends it.</summary>
		Hold
	}

	/// <summary>
	/// Minimal Audiobookshelf stand-in for queue-level upload tests: answers the duplicate search with
	/// an empty library and the upload POST according to <see cref="UploadServerBehavior"/>.
	/// </summary>
	private sealed class FakeAudiobookshelfServer : IDisposable
	{
		private readonly HttpListener listener;
		private readonly CancellationTokenSource stopped = new();
		private readonly UploadServerBehavior behavior;

		public string Url { get; }
		public TaskCompletionSource UploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public List<string> Errors { get; } = [];

		private FakeAudiobookshelfServer(HttpListener listener, string url, UploadServerBehavior behavior)
		{
			this.listener = listener;
			this.behavior = behavior;
			Url = url;
			_ = Task.Run(ServeAsync);
		}

		public static FakeAudiobookshelfServer Start(UploadServerBehavior behavior)
		{
			for (var attempt = 0; ; attempt++)
			{
				var url = $"http://127.0.0.1:{FreePort()}";
				var listener = new HttpListener();
				listener.Prefixes.Add(url + "/");
				try
				{
					listener.Start();
					return new FakeAudiobookshelfServer(listener, url, behavior);
				}
				catch (HttpListenerException) when (attempt < 5)
				{
					listener.Close();
				}
			}
		}

		private static int FreePort()
		{
			var probe = new TcpListener(IPAddress.Loopback, 0);
			probe.Start();
			try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
			finally { probe.Stop(); }
		}

		private async Task ServeAsync()
		{
			while (listener.IsListening)
			{
				HttpListenerContext context;
				try { context = await listener.GetContextAsync(); }
				catch (Exception) { return; }
				_ = Task.Run(() => HandleAsync(context));
			}
		}

		private async Task HandleAsync(HttpListenerContext context)
		{
			try
			{
				if (context.Request.HttpMethod == "GET")
				{
					await WriteAsync(context.Response, 200, "{\"book\":[]}");
					return;
				}

				UploadStarted.TrySetResult();

				if (behavior == UploadServerBehavior.Hold)
				{
					try { await Task.Delay(Timeout.Infinite, stopped.Token); }
					catch (OperationCanceledException) { }
					return;
				}

				await context.Request.InputStream.CopyToAsync(Stream.Null, stopped.Token);
				if (behavior == UploadServerBehavior.Fail)
					await WriteAsync(context.Response, 500, "upload failed");
				else
					await WriteAsync(context.Response, 200, "{\"success\":true}");
			}
			catch (Exception ex)
			{
				lock (Errors)
					Errors.Add(ex.Message);
			}
		}

		private static async Task WriteAsync(HttpListenerResponse response, int status, string body)
		{
			var bytes = Encoding.UTF8.GetBytes(body);
			response.StatusCode = status;
			response.ContentType = "application/json";
			response.ContentLength64 = bytes.Length;
			await response.OutputStream.WriteAsync(bytes);
			response.Close();
		}

		public void Dispose()
		{
			stopped.Cancel();
			listener.Close();
			stopped.Dispose();
		}
	}
}