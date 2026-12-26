using ApplicationServices;
using AssertionHelper;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ApplicationServices.Tests;

[TestClass]
public class ProgressStreamTests
{
	[TestMethod]
	public void Read_reports_bytes_read_to_callback()
	{
		var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
		using var inner = new MemoryStream(data);
		long reportedBytes = 0;
		using var sut = new ProgressStream(inner, count => reportedBytes += count);

		var buffer = new byte[4];
		var read = sut.Read(buffer, 0, 4);

		read.Should().Be(4);
		reportedBytes.Should().Be(4);

		read = sut.Read(buffer, 0, 4);
		read.Should().Be(4);
		reportedBytes.Should().Be(8);
	}

	[TestMethod]
	public async Task ReadAsync_reports_bytes_read_to_callback()
	{
		var data = new byte[] { 10, 20, 30, 40, 50 };
		using var inner = new MemoryStream(data);
		long reportedBytes = 0;
		using var sut = new ProgressStream(inner, count => reportedBytes += count);

		var buffer = new byte[3];
		var read = await sut.ReadAsync(buffer, 0, 3);

		read.Should().Be(3);
		reportedBytes.Should().Be(3);

		read = await sut.ReadAsync(buffer, 0, 3);
		read.Should().Be(2);
		reportedBytes.Should().Be(5);
	}

	[TestMethod]
	public async Task CopyToAsync_reports_total_bytes_copied()
	{
		var data = new byte[1024];
		Random.Shared.NextBytes(data);
		using var inner = new MemoryStream(data);
		long reportedBytes = 0;
		using var sut = new ProgressStream(inner, count => reportedBytes += count);

		using var destination = new MemoryStream();
		await sut.CopyToAsync(destination);

		destination.ToArray().Should().BeEquivalentTo(data);
		reportedBytes.Should().Be(1024);
	}

	[TestMethod]
	public void Properties_delegate_to_inner_stream()
	{
		var data = new byte[100];
		using var inner = new MemoryStream(data);
		using var sut = new ProgressStream(inner, _ => { });

		sut.CanRead.Should().BeTrue();
		sut.CanSeek.Should().BeTrue();
		sut.CanWrite.Should().BeTrue();
		sut.Length.Should().Be(100);
		sut.Position.Should().Be(0);

		sut.Position = 50;
		inner.Position.Should().Be(50);
	}

	[TestMethod]
	public void Dispose_disposes_inner_stream()
	{
		var inner = new MemoryStream(new byte[10]);
		var sut = new ProgressStream(inner, _ => { });

		sut.Dispose();

		Assert.ThrowsExactly<ObjectDisposedException>(() => inner.ReadByte());
	}

	[TestMethod]
	public void SynchronousProgress_reports_in_call_order()
	{
		var calls = new List<int>();
		IProgress<int> progress = new SynchronousProgress<int>(calls.Add);
		progress.Report(1);
		progress.Report(2);
		calls.Should().BeEquivalentTo(new[] { 1, 2 });
	}

	[TestMethod]
	public void SynchronousProgress_propagates_handler_exception()
	{
		var exception = new InvalidOperationException("progress failed");
		IProgress<int> progress = new SynchronousProgress<int>(_ => throw exception);
		Assert.ThrowsExactly<InvalidOperationException>(() => progress.Report(1)).Should().BeSameAs(exception);
	}

	[TestMethod]
	public void SynchronousProgress_has_no_post_completion_callbacks()
	{
		var completed = false;
		var calls = 0;
		IProgress<int> progress = new SynchronousProgress<int>(_ =>
		{
			if (completed) throw new InvalidOperationException("callback after completion");
			calls++;
		});
		progress.Report(1);
		completed = true;
		calls.Should().Be(1);
	}

	[TestMethod]
	public async Task UploadBookAsync_propagates_network_exception_and_disposes_file_streams()
	{
		var tempFile = Path.Combine(Path.GetTempPath(), $"libation-upload-test-{Guid.NewGuid():N}.m4b");
		await File.WriteAllBytesAsync(tempFile, new byte[64]);

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		var uploadReceived = false;
		var serverTask = RunServerAsync(listener, client =>
		{
			uploadReceived = true;
			// A zero timeout resets the connection. Disposing the client would close it normally.
			client.Client.Close(0);
			return Task.CompletedTask;
		});

		try
		{
			await Assert.ThrowsAsync<HttpRequestException>(() =>
				AudiobookshelfApiService.UploadBookAsync(
					$"http://127.0.0.1:{port}",
					"test-token",
					"lib-1",
					"folder-1",
					"Test Book",
					"Test Author",
					null,
					[tempFile],
					"B0TEST0001"));

			uploadReceived.Should().BeTrue();
		}
		finally
		{
			listener.Stop();
			await serverTask;
			File.Delete(tempFile);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_propagates_progress_callback_exception_and_disposes_file_streams()
	{
		var tempFile = Path.Combine(Path.GetTempPath(), $"libation-upload-test-{Guid.NewGuid():N}.m4b");
		await File.WriteAllBytesAsync(tempFile, new byte[64]);
		var expected = new InvalidOperationException("progress failed");

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		var serverTask = RunServerAsync(listener, client => client.GetStream().CopyToAsync(Stream.Null));

		try
		{
			var progress = new SynchronousProgress<(long bytesSent, long totalBytes)>(p =>
			{
				if (p.bytesSent > 0)
					throw expected;
			});

			var actual = await Assert.ThrowsAsync<Exception>(() =>
				AudiobookshelfApiService.UploadBookAsync(
					$"http://127.0.0.1:{port}",
					"test-token",
					"lib-1",
					"folder-1",
					"Test Book",
					"Test Author",
					null,
					[tempFile],
					"B0TEST0001",
					progress));

			actual.GetBaseException().Should().BeSameAs(expected);
		}
		finally
		{
			listener.Stop();
			await serverTask;
			File.Delete(tempFile);
		}
	}

	[TestMethod]
	public async Task UploadBookAsync_stops_waiting_for_the_server_when_the_token_is_cancelled()
	{
		var tempFile = Path.Combine(Path.GetTempPath(), $"libation-upload-cancel-{Guid.NewGuid():N}.m4b");
		await File.WriteAllBytesAsync(tempFile, new byte[64]);

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		using var serverStop = new CancellationTokenSource();
		var uploadReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var serverTask = RunServerAsync(listener, async _ =>
		{
			uploadReceived.TrySetResult();
			try { await Task.Delay(Timeout.Infinite, serverStop.Token); }
			catch (OperationCanceledException) { }
		});
		using var cts = new CancellationTokenSource();

		try
		{
			var uploadTask = AudiobookshelfApiService.UploadBookAsync(
				$"http://127.0.0.1:{port}",
				"test-token",
				"lib-1",
				"folder-1",
				"Test Book",
				"Test Author",
				null,
				[tempFile],
				"B0TEST0001",
				progress: null,
				cancellationToken: cts.Token);

			var started = await Task.WhenAny(uploadReceived.Task, Task.Delay(TimeSpan.FromSeconds(10)));
			Assert.AreSame(uploadReceived.Task, started, "The upload never reached the server.");

			cts.Cancel();

			var finished = await Task.WhenAny(uploadTask, Task.Delay(TimeSpan.FromSeconds(10)));
			Assert.AreSame(uploadTask, finished, "The upload kept running after its token was cancelled.");
			try
			{
				await uploadTask;
				Assert.Fail("The upload should have been cancelled.");
			}
			catch (OperationCanceledException)
			{
			}
		}
		finally
		{
			serverStop.Cancel();
			listener.Stop();
			await serverTask;
			File.Delete(tempFile);
		}
	}

	/// <summary>
	/// Answers the BookExistsAsync pre-check with an error, then hands the upload's connection to <paramref name="onUpload"/>.
	/// The request headers are always read first. If the server resets a connection the client is still setting up,
	/// HttpClient can throw a bare SocketException instead of an HttpRequestException.
	/// </summary>
	private static async Task RunServerAsync(TcpListener listener, Func<TcpClient, Task> onUpload)
	{
		while (true)
		{
			TcpClient client;
			try { client = await listener.AcceptTcpClientAsync(); }
			catch { return; } // the listener was stopped

			using (client)
			{
				try
				{
					var stream = client.GetStream();
					var reader = new StreamReader(stream);
					var requestLine = await reader.ReadLineAsync();
					while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }

					if (requestLine?.StartsWith("POST ") is true)
						await onUpload(client);
					else
						await stream.WriteAsync("HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
				}
				catch (IOException) { /* the client closed the connection */ }
			}
		}
	}
}
