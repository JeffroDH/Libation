using ApplicationServices;
using DataLayer;
using Dinah.Core.ErrorHandling;
using FileManager;
using LibationFileManager;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace FileLiberator;

public class UploadToAudiobookshelf : Processable, IProcessable<UploadToAudiobookshelf>
{
	internal enum UploadFailureKind { Cancellation, Network, Other }

	public override string Name => "Upload to Audiobookshelf";

	public enum UploadOutcome { Uploaded, AlreadyExists, NoFilesFound, Failed, Cancelled }

	public sealed class UploadOutcomeEventArgs(UploadOutcome outcome, string message) : EventArgs
	{
		public UploadOutcome Outcome { get; } = outcome;
		public string Message { get; } = message;
	}

	/// <summary>
	/// Raised exactly once per processed book, classifying what happened and why.
	/// <para/>
	/// Upload failures are reported here rather than through the returned <see cref="StatusHandler"/>.
	/// A non-success StatusHandler marks the book as a bad book: the GUI process queue breaks its step
	/// loop and raises the Abort/Retry/Ignore dialog. Uploading is a courtesy step layered onto
	/// liberation and must never fail the book, so <see cref="ProcessAsync"/> always reports success.
	/// </summary>
	public event EventHandler<UploadOutcomeEventArgs>? OutcomeDetermined;

	private void OnOutcomeDetermined(UploadOutcome outcome, string message)
		=> OutcomeDetermined?.Invoke(this, new UploadOutcomeEventArgs(outcome, message));

	private CancellationTokenSource? CancellationTokenSource { get; set; }
	private volatile bool cancelRequested;

	/// <summary>
	/// Stops an upload in progress. Safe to call before processing starts or after it has finished:
	/// the request flag is picked up when the upload begins, and the upload's own token is cancelled
	/// once it is running.
	/// </summary>
	public async Task CancelAsync()
	{
		cancelRequested = true;

		var cts = CancellationTokenSource;
		if (cts is null)
			return;

		try
		{
			await cts.CancelAsync();
		}
		catch (ObjectDisposedException)
		{
			// The upload finished while cancellation was being requested.
		}
	}

	public override bool Validate(LibraryBook libraryBook)
	{
		if (!Configuration.AudiobookshelfEnabled)
			return false;

		if (string.IsNullOrWhiteSpace(Configuration.AudiobookshelfServerUrl)
			|| string.IsNullOrWhiteSpace(Configuration.AudiobookshelfApiToken)
			|| string.IsNullOrWhiteSpace(Configuration.AudiobookshelfLibraryId)
			|| string.IsNullOrWhiteSpace(Configuration.AudiobookshelfFolderId))
			return false;

		// Deliberately narrower than Book.AudioExists, which also accepts LiberatedStatus.Error.
		// An errored liberation may have left partial files; uploading those is worse than skipping.
		return libraryBook.Book.UserDefinedItem.BookStatus == LiberatedStatus.Liberated;
	}

	/// <summary>
	/// Same status rule as <see cref="Validate"/>, on its own so the GUI can decide which selected books
	/// are worth offering before it has a configured uploader to ask.
	/// </summary>
	public static bool IsUploadCandidate(LibraryBook libraryBook)
		=> libraryBook.Book.UserDefinedItem.BookStatus == LiberatedStatus.Liberated;

	/// <summary>
	/// The titles from a selection that can be uploaded from the copies already on disk: liberated only
	/// (an errored liberation may have left partial files), de-duplicated by product id, original order kept.
	/// </summary>
	public static LibraryBook[] GetUploadCandidates(IEnumerable<LibraryBook> libraryBooks)
		=> libraryBooks
			.Where(IsUploadCandidate)
			.DistinctBy(lb => lb.Book.AudibleProductId, StringComparer.OrdinalIgnoreCase)
			.ToArray();

	/// <summary>
	/// Describes everything missing from the Audiobookshelf settings, or an empty list when uploads can run.
	/// Shared by the CLI upload command and the GUI queue so both report an incomplete setup the same way.
	/// </summary>
	public static List<string> GetConfigurationErrors(Configuration config)
	{
		ArgumentNullException.ThrowIfNull(config);

		var errors = new List<string>();

		if (!config.AudiobookshelfEnabled)
			errors.Add("Audiobookshelf upload is turned off.");
		if (string.IsNullOrWhiteSpace(config.AudiobookshelfServerUrl))
			errors.Add("Server URL is not set.");
		if (string.IsNullOrWhiteSpace(config.AudiobookshelfApiToken))
			errors.Add("API token is not set.");
		if (string.IsNullOrWhiteSpace(config.AudiobookshelfLibraryId))
			errors.Add("No library is selected.");
		if (string.IsNullOrWhiteSpace(config.AudiobookshelfFolderId))
			errors.Add("No folder is selected.");

		return errors;
	}

	public override async Task<StatusHandler> ProcessAsync(LibraryBook libraryBook)
	{
		OnBegin(libraryBook);
		var cts = new CancellationTokenSource();
		CancellationTokenSource = cts;
		var cancellationToken = cts.Token;
		try
		{
			if (cancelRequested)
				await cts.CancelAsync();
			cancellationToken.ThrowIfCancellationRequested();

			var files = GetFilesToUpload(libraryBook);
			if (files.Count == 0)
			{
				const string message = "No audio files found on disk to upload";
				OnStatusUpdate(message);
				Serilog.Log.Logger.Warning("No audio files found on disk to upload for {Book}", libraryBook.LogFriendly());
				OnOutcomeDetermined(UploadOutcome.NoFilesFound, message);
				return new StatusHandler();
			}

			OnStatusUpdate($"Uploading {files.Count} file(s) to Audiobookshelf...");

			var destination = ResolveUploadDestination(libraryBook.Book, Configuration);
			var title = destination.IsPodcast
				? ResolvePodcastShowTitle(libraryBook.Book)
				: libraryBook.Book.TitleWithSubtitle;
			var author = destination.IsPodcast ? null : libraryBook.Book.AuthorNames;
			var series = destination.IsPodcast ? null : libraryBook.Book.SeriesNames();

			var progress = new SynchronousProgress<(long bytesSent, long totalBytes)>(p =>
			{
				var progressPercent = p.totalBytes > 0 ? 100.0 * p.bytesSent / p.totalBytes : 100.0;
				OnStreamingProgressChanged(new Dinah.Core.Net.Http.DownloadProgress
				{
					ProgressPercentage = progressPercent,
					BytesReceived = p.bytesSent,
					TotalBytesToReceive = p.totalBytes
				});
			});

			var upload = await AudiobookshelfApiService.UploadBookAsync(
				Configuration.AudiobookshelfServerUrl!,
				Configuration.AudiobookshelfApiToken!,
				destination.LibraryId,
				destination.FolderId,
				title,
				author,
				series,
				files,
				libraryBook.Book.AudibleProductId,
				progress,
				cancellationToken,
				destination.IsPodcast);
			cancellationToken.ThrowIfCancellationRequested();

			if (upload.Result == AudiobookshelfApiService.UploadResult.Success)
			{
				OnStreamingTimeRemaining(TimeSpan.Zero);
				const string message = "Upload to Audiobookshelf completed successfully";
				OnStatusUpdate(message);
				OnOutcomeDetermined(UploadOutcome.Uploaded, message);
				return new StatusHandler();
			}
			else if (upload.Result == AudiobookshelfApiService.UploadResult.AlreadyExists)
			{
				const string message = "Book already exists on Audiobookshelf; skipping upload";
				OnStatusUpdate(message);
				Serilog.Log.Logger.Information("Book already exists on Audiobookshelf, skipping upload: {Book}", libraryBook.LogFriendly());
				OnOutcomeDetermined(UploadOutcome.AlreadyExists, message);
				return new StatusHandler();
			}
			else
			{
				var message = string.IsNullOrWhiteSpace(upload.FailureMessage)
					? "Upload to Audiobookshelf failed; book remains liberated on disk"
					: upload.FailureMessage;
				OnStatusUpdate(message);
				Serilog.Log.Logger.Error("Audiobookshelf upload failed for {Book}, but continuing as soft-failure", libraryBook.LogFriendly());
				// Soft-fail: log the error but do not mark the book as failed
				OnOutcomeDetermined(UploadOutcome.Failed, message + (message.Contains("See log for details.", StringComparison.Ordinal) ? "" : ". See log for details."));
				return new StatusHandler();
			}
		}
		catch (Exception) when (cancellationToken.IsCancellationRequested)
		{
			const string message = "Upload to Audiobookshelf cancelled";
			OnStatusUpdate(message);
			Serilog.Log.Logger.Information("Upload to Audiobookshelf cancelled for {Book}", libraryBook.LogFriendly());
			OnOutcomeDetermined(UploadOutcome.Cancelled, message);
			return new StatusHandler { "Cancelled" };
		}
		catch (Exception ex)
		{
			var message = FormatUploadFailure(ex);
			Serilog.Log.Logger.Error(ex, "Error uploading {Book} to Audiobookshelf; continuing as soft-failure", libraryBook.LogFriendly());
			OnStatusUpdate(message);
			// Soft-fail: log the error but do not mark the book as failed
			OnOutcomeDetermined(UploadOutcome.Failed, message);
			return new StatusHandler();
		}
		finally
		{
			OnCompleted(libraryBook);
			if (ReferenceEquals(CancellationTokenSource, cts))
				CancellationTokenSource = null;
			cts.Dispose();
		}
	}

	internal static UploadFailureKind ClassifyUploadFailure(Exception ex)
	{
		// Cancellation must win over a SocketException/HttpRequestException nested in a wrapper.
		if (ContainsException<OperationCanceledException>(ex))
			return UploadFailureKind.Cancellation;

		for (var current = ex; current is not null; current = current.InnerException)
		{
			if (current is SocketException socket
				&& IsConnectionSocketError(socket.SocketErrorCode))
				return UploadFailureKind.Network;

			if (current is HttpRequestException request
				&& IsConnectionHttpError(request.HttpRequestError))
				return UploadFailureKind.Network;

			if (current is HttpIOException http
				&& IsConnectionHttpError(http.HttpRequestError))
				return UploadFailureKind.Network;
		}

		return UploadFailureKind.Other;
	}

	internal static string FormatUploadFailure(Exception ex)
	{
		var kind = ClassifyUploadFailure(ex);
		var category = kind switch
		{
			UploadFailureKind.Cancellation => "cancelled or timed out",
			UploadFailureKind.Network => "network failure",
			_ => "failure"
		};

		var detail = ex.GetBaseException().Message.ReplaceLineEndings(" ").Trim();
		return $"Audiobookshelf upload {category}: {detail}. See log for details.";
	}

	private static bool ContainsException<T>(Exception ex) where T : Exception
	{
		for (var current = ex; current is not null; current = current.InnerException)
			if (current is T)
				return true;
		return false;
	}

	private static bool IsConnectionSocketError(SocketError error)
		=> error is SocketError.ConnectionAborted
			or SocketError.ConnectionRefused
			or SocketError.ConnectionReset
			or SocketError.HostDown
			or SocketError.HostNotFound
			or SocketError.HostUnreachable
			or SocketError.NetworkDown
			or SocketError.NetworkReset
			or SocketError.NetworkUnreachable
			or SocketError.NoData
			or SocketError.NotConnected
			or SocketError.NotInitialized
			or SocketError.Shutdown
			or SocketError.TimedOut
			or SocketError.TryAgain;

	private static bool IsConnectionHttpError(HttpRequestError error)
		=> error is HttpRequestError.ConnectionError
			or HttpRequestError.NameResolutionError
			or HttpRequestError.SecureConnectionError
			or HttpRequestError.ProxyTunnelError
			or HttpRequestError.ResponseEnded
			or HttpRequestError.HttpProtocolError
			or HttpRequestError.InvalidResponse;

	/// <summary>
	/// Resolves a book's audio files by both the path cache and a live scan of the Books directory.
	/// <para/>
	/// Must not use <see cref="FilePathCache"/> alone. A book can be liberated - and so pass
	/// <see cref="Validate"/>, which reads a database status - while having no cache entry at all.
	/// </summary>
	internal static List<string> GetAudioFilesOnDisk(string productId)
		=> AudibleFileStorage.Audio.GetPaths(productId)
		.Select(p => (string)p)
		.Where(File.Exists)
		.ToList();

	/// <summary>
	/// Composes the final upload payload from one preferred audio format, in deterministic order,
	/// followed by cover art and optional PDFs at most once.
	/// </summary>
	internal static List<string> BuildUploadFileList(IEnumerable<string> audioPaths, string? coverPath, IEnumerable<string>? pdfPaths = null)
	{
		var audioFiles = audioPaths
			.Where(p => !string.IsNullOrWhiteSpace(p))
			.Where(p => FileTypes.GetFileTypeFromPath(p) == FileType.Audio)
			.Distinct(StringComparer.Ordinal)
			.ToList();

		if (audioFiles.Count == 0)
			return [];

		var m4bFiles = audioFiles
			.Where(p => p.EndsWith(".m4b", StringComparison.OrdinalIgnoreCase))
			.ToList();
		var preferredAudioFiles = m4bFiles.Count > 0
			? m4bFiles
			: audioFiles.Any(p => p.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
				? audioFiles.Where(p => p.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)).ToList()
				: audioFiles;

		var files = preferredAudioFiles
			.OrderBy(p => p, StringComparer.Ordinal)
			.Where(p => !string.Equals(p, coverPath, StringComparison.Ordinal))
			.ToList();

		if (!string.IsNullOrWhiteSpace(coverPath))
			files.Add(coverPath);

		files.AddRange((pdfPaths ?? [])
			.Where(p => !string.IsNullOrWhiteSpace(p) && FileTypes.GetFileTypeFromPath(p) == FileType.PDF)
			.OrderBy(p => p, StringComparer.Ordinal));

		return files.Distinct(StringComparer.Ordinal).ToList();
	}

	internal List<string> GetFilesToUpload(LibraryBook libraryBook)
	{
		var audioFiles = GetAudioFilesOnDisk(libraryBook.Book.AudibleProductId);
		if (audioFiles.Count == 0)
			return [];

		var pdfFiles = Configuration.AudiobookshelfIncludePdfs
			? FilePathCache.GetFiles(libraryBook.Book.AudibleProductId)
				.Where(f => f.fileType == FileType.PDF)
				.Select(f => (string)f.path)
				.Where(File.Exists)
			: Enumerable.Empty<string>();

		return BuildUploadFileList(audioFiles, GetCoverArtPath(libraryBook, audioFiles.FirstOrDefault()), pdfFiles);
	}

	private static string? GetCoverArtPath(LibraryBook libraryBook, string? firstAudioFile)
	{
		if (firstAudioFile is null || Path.GetDirectoryName(firstAudioFile) is not string dir)
			return null;

		// Same naming as DownloadDecryptBook.DownloadCoverArt
		var expectedPath = AudibleFileStorage.Audio.GetCustomDirFilename(
			libraryBook,
			dir,
			".jpg",
			returnFirstExisting: true);

		return FindSavedCover(libraryBook.Book.AudibleProductId, expectedPath);
	}

	/// <summary>
	/// The cover recorded for this book when it was saved or, without a record, the one at
	/// <paramref name="expectedPath"/>. That path must contain the id: a template without it can give
	/// two books the same name, and a wrong cover is worse than none.
	/// </summary>
	internal static string? FindSavedCover(string productId, string expectedPath)
		=> FilePathCache.GetFiles(productId)
			.Select(f => (string)f.path)
			.Where(p => p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
			.Concat(expectedPath.Contains(productId, StringComparison.OrdinalIgnoreCase) ? [expectedPath] : [])
			.FirstOrDefault(File.Exists);

	internal readonly record struct UploadDestination(string LibraryId, string FolderId, bool IsPodcast);

	/// <summary>
	/// Podcast episodes go to the optional podcast library/folder when both are configured.
	/// Otherwise they use the book library/folder, matching earlier Libation behavior.
	/// </summary>
	internal static UploadDestination ResolveUploadDestination(Book book, Configuration config)
	{
		ArgumentNullException.ThrowIfNull(book);
		ArgumentNullException.ThrowIfNull(config);

		var bookLibraryId = config.AudiobookshelfLibraryId ?? "";
		var bookFolderId = config.AudiobookshelfFolderId ?? "";

		if (!book.IsEpisodeChild())
			return new UploadDestination(bookLibraryId, bookFolderId, IsPodcast: false);

		var podcastLibraryId = config.AudiobookshelfPodcastLibraryId;
		var podcastFolderId = config.AudiobookshelfPodcastFolderId;
		var hasPodcastLibrary = !string.IsNullOrWhiteSpace(podcastLibraryId);
		var hasPodcastFolder = !string.IsNullOrWhiteSpace(podcastFolderId);

		if (hasPodcastLibrary && hasPodcastFolder)
			return new UploadDestination(podcastLibraryId!, podcastFolderId!, IsPodcast: true);

		if (hasPodcastLibrary || hasPodcastFolder)
		{
			Serilog.Log.Logger.Warning(
				"Audiobookshelf podcast library and folder must both be set to upload episodes to a podcast library. Falling back to the book library/folder for {Asin}.",
				book.AudibleProductId);
		}

		return new UploadDestination(bookLibraryId, bookFolderId, IsPodcast: false);
	}

	/// <summary>
	/// Audiobookshelf places a podcast upload at <c>&lt;folder&gt;/&lt;sanitizedTitle&gt;/</c>, so the title
	/// must be the show name rather than the episode title.
	/// </summary>
	internal static string ResolvePodcastShowTitle(Book book)
	{
		ArgumentNullException.ThrowIfNull(book);

		var seriesLinks = book.SeriesLink.ToList();
		if (seriesLinks.Count == 1 && !string.IsNullOrWhiteSpace(seriesLinks[0].Series.Name))
			return seriesLinks[0].Series.Name!;

		var seriesNames = seriesLinks
			.Select(link => link.Series.Name)
			.Where(name => !string.IsNullOrWhiteSpace(name))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();
		if (seriesNames.Count == 1)
			return seriesNames[0]!;

		Serilog.Log.Logger.Warning(
			"No podcast show name found for episode {Asin}; using the episode title '{Title}' for the Audiobookshelf upload.",
			book.AudibleProductId,
			book.TitleWithSubtitle);
		return book.TitleWithSubtitle;
	}

	public static UploadToAudiobookshelf Create(Configuration config) => new() { Configuration = config };
	private UploadToAudiobookshelf() { }
}
