using ApplicationServices;
using AssertionHelper;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace ApplicationServices.Tests;

[TestClass]
public class AudiobookshelfUploadTests
{
	[TestMethod]
	[DataRow(HttpStatusCode.Conflict, "", true)]
	[DataRow(HttpStatusCode.Conflict, """{"code":"UPLOAD_PATH_EXISTS","error":"File already exists"}""", true)]
	[DataRow(HttpStatusCode.InternalServerError, "Destination already exists", true)]
	[DataRow(HttpStatusCode.InternalServerError, "disk full", false)]
	[DataRow(HttpStatusCode.Forbidden, "Forbidden", false)]
	[DataRow(HttpStatusCode.OK, "", false)]
	public void IsAlreadyExistsUploadResponse_treats_409_and_legacy_500(HttpStatusCode status, string body, bool expected)
	{
		AudiobookshelfApiService.IsAlreadyExistsUploadResponse(status, body).Should().Be(expected);
	}

	[TestMethod]
	[DataRow("/books/Episode [B0EPISODE1].m4b", "B0EPISODE1", "Episode [B0EPISODE1].m4b")]
	[DataRow("/books/cover.jpg", "B0EPISODE1", "cover [B0EPISODE1].jpg")]
	[DataRow("/books/supplement.PDF", "B0EPISODE1", "supplement [B0EPISODE1].PDF")]
	[DataRow("/books/cover.jpg", null, "cover.jpg")]
	public void PodcastUploadFileName_adds_asin_only_when_missing(string path, string? asin, string expected)
	{
		AudiobookshelfApiService.PodcastUploadFileName(path, asin).Should().Be(expected);
	}

	[TestMethod]
	public void Library_helpers_separate_book_and_podcast_media_types()
	{
		var book = new AudiobookshelfApiService.Library("b1", "Books", "book", []);
		var podcast = new AudiobookshelfApiService.Library("p1", "Podcasts", "podcast", []);
		var unspecified = new AudiobookshelfApiService.Library("u1", "Legacy", "book", []);

		AudiobookshelfApiService.IsBookLibrary(book).Should().BeTrue();
		AudiobookshelfApiService.IsPodcastLibrary(book).Should().BeFalse();
		AudiobookshelfApiService.IsPodcastLibrary(podcast).Should().BeTrue();
		AudiobookshelfApiService.IsBookLibrary(podcast).Should().BeFalse();
		AudiobookshelfApiService.IsBookLibrary(unspecified).Should().BeTrue();
	}

	[TestMethod]
	public async Task GetLibrariesAsync_returns_book_and_podcast_libraries()
	{
		using var server = FakeUploadServer.Start();
		server.LibrariesJson = LibrariesJson(
			LibraryJson("book-1", "Audiobooks", "book", "folder-b", "/books"),
			LibraryJson("pod-1", "Podcasts", "podcast", "folder-p", "/podcasts"));

		var libraries = await AudiobookshelfApiService.GetLibrariesAsync(server.Url, "test-token");

		libraries.Should().HaveCount(2);
		libraries.Count(AudiobookshelfApiService.IsBookLibrary).Should().Be(1);
		libraries.Count(AudiobookshelfApiService.IsPodcastLibrary).Should().Be(1);
		libraries.Single(AudiobookshelfApiService.IsPodcastLibrary).Folders[0].Id.Should().Be("folder-p");
	}

	[TestMethod]
	public async Task ConnectAsync_succeeds_when_the_server_has_only_podcast_libraries()
	{
		using var server = FakeUploadServer.Start();
		server.LibrariesJson = LibrariesJson(
			LibraryJson("pod-1", "Podcasts", "podcast", "folder-p", "/podcasts"));

		var result = await AudiobookshelfApiService.ConnectAsync(server.Url, "test-token");

		result.Success.Should().BeTrue();
		result.Libraries.Should().HaveCount(1);
		AudiobookshelfApiService.IsPodcastLibrary(result.Libraries[0]).Should().BeTrue();
	}

	[TestMethod]
	public async Task ConnectAsync_fails_when_the_server_has_no_libraries()
	{
		using var server = FakeUploadServer.Start();
		server.LibrariesJson = """{"libraries":[]}""";

		var result = await AudiobookshelfApiService.ConnectAsync(server.Url, "test-token");

		result.Success.Should().BeFalse();
		result.StatusMessage.Should().Be("No libraries found. Check your settings.");
	}

	[TestMethod]
	public async Task UploadBookAsync_treats_http_409_as_already_exists_for_books()
	{
		using var server = FakeUploadServer.Start();
		server.UploadStatus = HttpStatusCode.Conflict;
		server.UploadBody = """{"code":"UPLOAD_PATH_EXISTS","error":"File already exists"}""";
		var file = WriteTempAudio();

		try
		{
			var result = await UploadAsync(server, file, isPodcast: false);

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.AlreadyExists, result.Result);
			Assert.IsTrue(server.SearchCount > 0);
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_treats_http_409_as_already_exists_for_podcasts()
	{
		using var server = FakeUploadServer.Start();
		server.UploadStatus = HttpStatusCode.Conflict;
		server.UploadBody = """{"code":"UPLOAD_PATH_EXISTS","error":"File already exists"}""";
		var file = WriteTempAudio();

		try
		{
			var result = await UploadAsync(server, file, isPodcast: true, title: "My Show");

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.AlreadyExists, result.Result);
			Assert.AreEqual(0, server.SearchCount);
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_keeps_legacy_http_500_already_exists_handling()
	{
		using var server = FakeUploadServer.Start();
		server.UploadStatus = HttpStatusCode.InternalServerError;
		server.UploadBody = "Upload failed: destination already exists";
		var file = WriteTempAudio();

		try
		{
			var book = await UploadAsync(server, file, isPodcast: false);
			Assert.AreEqual(AudiobookshelfApiService.UploadResult.AlreadyExists, book.Result);

			var podcast = await UploadAsync(server, file, isPodcast: true, title: "My Show");
			Assert.AreEqual(AudiobookshelfApiService.UploadResult.AlreadyExists, podcast.Result);
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_podcast_403_reports_update_permission_requirement()
	{
		using var server = FakeUploadServer.Start();
		server.UploadStatus = HttpStatusCode.Forbidden;
		server.UploadBody = "Forbidden";
		var file = WriteTempAudio();

		try
		{
			var result = await UploadAsync(server, file, isPodcast: true, title: "My Show");

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.Failed, result.Result);
			result.FailureMessage.Should().Be(AudiobookshelfApiService.PodcastUpdatePermissionFailureMessage);
			StringAssert.Contains(result.FailureMessage, "Update permission");
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_book_403_does_not_use_the_podcast_permission_message()
	{
		using var server = FakeUploadServer.Start();
		server.UploadStatus = HttpStatusCode.Forbidden;
		server.UploadBody = "Forbidden";
		var file = WriteTempAudio();

		try
		{
			var result = await UploadAsync(server, file, isPodcast: false);

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.Failed, result.Result);
			Assert.IsNull(result.FailureMessage);
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_podcast_payload_uses_show_title_and_omits_author_series_and_overwrite()
	{
		using var server = FakeUploadServer.Start();
		var audio = WriteTempAudio("Episode [B0EPISODE1].m4b");
		var cover = WriteTempFile("cover.jpg");

		try
		{
			var result = await AudiobookshelfApiService.UploadBookAsync(
				server.Url,
				"test-token",
				"pod-1",
				"folder-p",
				"My Show",
				"Host Name",
				"Should Be Omitted",
				[audio, cover],
				"B0EPISODE1",
				isPodcast: true);

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.Success, result.Result);
			Assert.AreEqual(0, server.SearchCount);
			Assert.IsNotNull(server.LastUploadBody);
			StringAssert.Contains(server.LastUploadBody, "My Show");
			Assert.IsFalse(server.LastUploadBody!.Contains("name=author", StringComparison.Ordinal));
			Assert.IsFalse(server.LastUploadBody.Contains("name=series", StringComparison.Ordinal));
			Assert.IsFalse(server.LastUploadBody.Contains("name=overwrite", StringComparison.Ordinal));
			StringAssert.Contains(server.LastUploadBody, "name=library");
			StringAssert.Contains(server.LastUploadBody, "pod-1");
			StringAssert.Contains(server.LastUploadBody, "folder-p");
			StringAssert.Contains(server.LastUploadBody, "Episode [B0EPISODE1].m4b");
			StringAssert.Contains(server.LastUploadBody, "cover [B0EPISODE1].jpg");
		}
		finally
		{
			DeleteTempFile(audio);
			DeleteTempFile(cover);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_book_payload_still_sends_author_and_series()
	{
		using var server = FakeUploadServer.Start();
		var file = WriteTempAudio();

		try
		{
			var result = await AudiobookshelfApiService.UploadBookAsync(
				server.Url,
				"test-token",
				"book-1",
				"folder-b",
				"Dune",
				"Frank Herbert",
				"Dune Chronicles",
				[file],
				"B0TEST0001");

			Assert.AreEqual(AudiobookshelfApiService.UploadResult.Success, result.Result);
			StringAssert.Contains(server.LastUploadBody, "name=author");
			StringAssert.Contains(server.LastUploadBody, "Frank Herbert");
			StringAssert.Contains(server.LastUploadBody, "name=series");
			StringAssert.Contains(server.LastUploadBody, "Dune Chronicles");
			Assert.IsFalse(server.LastUploadBody!.Contains("name=overwrite", StringComparison.Ordinal));
		}
		finally
		{
			DeleteTempFile(file);
		}
	}

	private static void DeleteTempFile(string path)
	{
		var directory = Path.GetDirectoryName(path);
		if (directory is not null && Directory.Exists(directory))
			Directory.Delete(directory, recursive: true);
	}

	private static Task<AudiobookshelfApiService.UploadAttempt> UploadAsync(
		FakeUploadServer server,
		string file,
		bool isPodcast,
		string title = "Test Book")
		=> AudiobookshelfApiService.UploadBookAsync(
			server.Url,
			"test-token",
			isPodcast ? "pod-1" : "book-1",
			isPodcast ? "folder-p" : "folder-b",
			title,
			"Test Author",
			"Test Series",
			[file],
			"B0TEST0001",
			isPodcast: isPodcast);

	private static string WriteTempAudio(string? fileName = null)
		=> WriteTempFile(fileName ?? $"libation-upload-{Guid.NewGuid():N}.m4b");

	private static string WriteTempFile(string fileName)
	{
		var directory = Path.Combine(Path.GetTempPath(), $"libation-abs-{Guid.NewGuid():N}");
		Directory.CreateDirectory(directory);
		var path = Path.Combine(directory, fileName);
		File.WriteAllText(path, "test content");
		return path;
	}

	private static string LibrariesJson(params string[] libraries)
		=> $"{{\"libraries\":[{string.Join(",", libraries)}]}}";

	private static string LibraryJson(string id, string name, string mediaType, string folderId, string folderPath)
		=> new JObject
		{
			["id"] = id,
			["name"] = name,
			["mediaType"] = mediaType,
			["folders"] = new JArray(new JObject
			{
				["id"] = folderId,
				["fullPath"] = folderPath,
			}),
		}.ToString();

	private sealed class FakeUploadServer : IDisposable
	{
		private readonly HttpListener listener;

		public string Url { get; }
		public string LibrariesJson { get; set; } = """{"libraries":[]}""";
		public HttpStatusCode UploadStatus { get; set; } = HttpStatusCode.OK;
		public string UploadBody { get; set; } = "";
		public string? LastUploadBody { get; private set; }
		public int SearchCount { get; private set; }

		private FakeUploadServer(HttpListener listener, string url)
		{
			this.listener = listener;
			Url = url;
			_ = Task.Run(ServeAsync);
		}

		public static FakeUploadServer Start()
		{
			for (var attempt = 0; ; attempt++)
			{
				var url = $"http://127.0.0.1:{FreePort()}";
				var listener = new HttpListener();
				listener.Prefixes.Add(url + "/");
				try
				{
					listener.Start();
					return new FakeUploadServer(listener, url);
				}
				catch (HttpListenerException) when (attempt < 5)
				{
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

				try
				{
					await HandleAsync(context);
				}
				catch
				{
					try { context.Response.Abort(); } catch { /* ignore */ }
				}
			}
		}

		private async Task HandleAsync(HttpListenerContext context)
		{
			var path = context.Request.Url?.AbsolutePath ?? "";
			if (path.Contains("/search", StringComparison.OrdinalIgnoreCase))
			{
				SearchCount++;
				await WriteAsync(context, HttpStatusCode.OK, """{"book":[]}""");
				return;
			}

			if (path.EndsWith("/api/libraries", StringComparison.OrdinalIgnoreCase))
			{
				await WriteAsync(context, HttpStatusCode.OK, LibrariesJson);
				return;
			}

			if (path.EndsWith("/api/upload", StringComparison.OrdinalIgnoreCase))
			{
				using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding);
				LastUploadBody = await reader.ReadToEndAsync();
				await WriteAsync(context, UploadStatus, UploadBody);
				return;
			}

			await WriteAsync(context, HttpStatusCode.NotFound, "");
		}

		private static async Task WriteAsync(HttpListenerContext context, HttpStatusCode status, string body)
		{
			var bytes = Encoding.UTF8.GetBytes(body);
			context.Response.StatusCode = (int)status;
			context.Response.ContentType = "application/json";
			context.Response.ContentLength64 = bytes.Length;
			await context.Response.OutputStream.WriteAsync(bytes);
			context.Response.Close();
		}

		public void Dispose() => listener.Close();
	}
}
