using ApplicationServices;
using AudibleApi;
using DataLayer;
using Dinah.Core;
using Dinah.Core.IO;
using FileManager;
using LibationFileManager;
using Mpeg4Lib;
using Mpeg4Lib.ID3;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FileLiberator;

/// <summary>
/// Saves a wishlist title's folder, metadata, cover, and optional sample without requesting a DRM audiobook license.
/// Saved state is the presence of files in the title's folder, not the owned-book liberated status.
/// </summary>
public static class WishlistBookSaver
{
	public const string SavedMarkerFileName = ".wishlist-saved";
	public const string PreviewTitlePrefix = "Preview: ";

	private static readonly HttpClient SampleClient = new();

	private static readonly string[] FullAudiobookExtensions = [".m4b", ".mp3", ".m4a", ".aax", ".aaxc", ".ogg", ".flac"];

	/// <summary>Test seam for the live library lookup. Production code leaves this null.</summary>
	internal static Func<LibraryBook, LibraryBook?>? CurrentLibraryBookLookup { get; set; }

	/// <summary>
	/// Wishlist titles, and unavailable former Plus library titles that were never downloaded,
	/// can have metadata, cover, and preview audio saved. Full-book downloads stay blocked
	/// while those Plus titles are absent.
	/// </summary>
	public static bool CanSavePreview(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		if (libraryBook.IsWishList)
			return true;

		return Configuration.Instance.ScanWishlist
			&& libraryBook.IsAudiblePlus
			&& libraryBook.AbsentFromLastScan
			&& !libraryBook.Book.AudioExists
			&& libraryBook.Book.UserDefinedItem.BookStatus is LiberatedStatus.NotLiberated
			&& !AudibleFileStorage.AaxcExists(libraryBook.Book.AudibleProductId);
	}

	public static bool IsSaved(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));
		if (!CanSavePreview(libraryBook))
			return false;

		try
		{
			var directory = GetSavedDirectory(libraryBook);
			if (directory is null || !Directory.Exists(directory))
				return false;

			if (File.Exists(Path.Combine(directory, SavedMarkerFileName)))
				return true;

			return Directory.EnumerateFiles(directory).Any();
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not check whether wishlist files exist for {@Book}.", libraryBook.LogFriendly());
			return false;
		}
	}

	public static string? GetSavedDirectory(LibraryBook libraryBook)
	{
		try
		{
			return AudibleFileStorage.Audio.GetPreviewDestinationDirectory(libraryBook, Configuration.Instance);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not resolve the wishlist folder for {@Book}.", libraryBook.LogFriendly());
			return null;
		}
	}

	/// <summary>
	/// Throws when the preview folder cannot be used. Does not fall back to a different location.
	/// </summary>
	public static void EnsurePreviewFolderAvailable()
		=> AudioFileStorageExt.GetPreviewRootDirectory();

	public static IReadOnlyList<LibraryBook> GetUnsavedWishlistBooks(IEnumerable<LibraryBook> libraryBooks)
		=> libraryBooks.Where(lb => CanSavePreview(lb) && !IsSaved(lb)).ToList();

	/// <summary>
	/// Re-reads the book from the library database. Queue snapshots and bulk-save lists can be stale
	/// by the time a save actually starts.
	/// </summary>
	public static LibraryBook RefreshLibraryBook(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		try
		{
			var current = CurrentLibraryBookLookup is not null
				? CurrentLibraryBookLookup(libraryBook)
				: DbContexts.GetLibraryBook_Flat_NoTracking(libraryBook.Book.AudibleProductId, account: libraryBook.Account);
			return current ?? libraryBook;
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not refresh {@Book} from the library database.", libraryBook.LogFriendly());
			return libraryBook;
		}
	}

	/// <summary>
	/// True when a preview save should still run: the live book is eligible, not already saved, and
	/// its folder does not already hold a full downloaded audiobook.
	/// </summary>
	public static bool ShouldSavePreviewNow(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		var current = RefreshLibraryBook(libraryBook);
		if (!CanSavePreview(current) || IsSaved(current))
			return false;

		var previewDirectory = GetSavedDirectory(current);
		if (FolderHasFullAudiobook(previewDirectory))
			return false;

		try
		{
			var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(current, Configuration.Instance);
			return !FolderHasFullAudiobook(booksDirectory);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not inspect the Books folder for {@Book}.", current.LogFriendly());
			return true;
		}
	}

	private static bool BooksFolderHasFullAudiobook(LibraryBook libraryBook)
	{
		try
		{
			return FolderHasFullAudiobook(AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance));
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not inspect the Books folder for {@Book}.", libraryBook.LogFriendly());
			return false;
		}
	}

	public static bool FolderHasFullAudiobook(string? directory)
	{
		if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
			return false;

		try
		{
			return Directory.EnumerateFiles(directory).Any(IsFullAudiobookFile);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not inspect {Directory} for a full audiobook.", directory);
			return false;
		}
	}

	/// <summary>
	/// Wishlist cover, metadata, sample, or marker files are still in the folder, so a full download
	/// should replace those files instead of writing numbered duplicates beside them.
	/// </summary>
	public static bool ShouldOverwriteExistingFiles(string? directory)
	{
		if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
			return false;

		try
		{
			if (File.Exists(Path.Combine(directory, SavedMarkerFileName)))
				return true;

			if (Directory.EnumerateFiles(directory, "*.sample.*").Any())
				return true;

			foreach (var metadataPath in Directory.EnumerateFiles(directory, "*.metadata.json"))
			{
				try
				{
					var metadata = JObject.Parse(File.ReadAllText(metadataPath));
					if (HasPreviewTitle(metadata))
						return true;
				}
				catch (Exception ex)
				{
					Serilog.Log.Logger.Debug(ex, "Could not read {MetadataPath} while looking for preview metadata.", metadataPath);
				}
			}

			return false;
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not inspect {Directory} for wishlist preview files.", directory);
			return false;
		}
	}

	public static async Task<string> SaveAsync(LibraryBook libraryBook, CancellationToken cancellationToken = default)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		libraryBook = RefreshLibraryBook(libraryBook);

		if (!CanSavePreview(libraryBook))
			throw new InvalidOperationException("Only wishlist titles and unavailable Plus titles can be saved with the preview action.");

		EnsurePreviewFolderAvailable();
		var destinationDir = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(libraryBook, Configuration.Instance);
		if (!ShouldSavePreviewNow(libraryBook) || FolderHasFullAudiobook(destinationDir) || BooksFolderHasFullAudiobook(libraryBook))
		{
			Serilog.Log.Logger.Information("Skipping preview save for {@Book}: it is no longer eligible, already saved, or already has a full audiobook.", libraryBook.LogFriendly());
			return destinationDir;
		}

		Directory.CreateDirectory(destinationDir);

		var api = await libraryBook.GetApiAsync();
		var item = await api.GetCatalogProductAsync(libraryBook.Book.AudibleProductId, CatalogOptions.ResponseGroupOptions.ALL_OPTIONS);

		libraryBook = RefreshLibraryBook(libraryBook);
		if (!CanSavePreview(libraryBook) || IsSaved(libraryBook) || FolderHasFullAudiobook(destinationDir) || BooksFolderHasFullAudiobook(libraryBook))
		{
			if (FolderHasFullAudiobook(destinationDir) || BooksFolderHasFullAudiobook(libraryBook))
			{
				CleanupPreviewArtifacts(libraryBook, destinationDir);
				RemoveSeparatePreviewFiles(libraryBook);
			}
			Serilog.Log.Logger.Information("Skipping preview save for {@Book}: it is no longer eligible, already saved, or a full audiobook arrived while preview files were being fetched.", libraryBook.LogFriendly());
			return destinationDir;
		}

		await SaveMetadataAsync(libraryBook, destinationDir, item, cancellationToken);
		SaveCoverArt(libraryBook, destinationDir, cancellationToken);
		await SaveSampleAsync(libraryBook, destinationDir, item, cancellationToken);

		if (FolderHasFullAudiobook(destinationDir) || BooksFolderHasFullAudiobook(libraryBook) || !CanSavePreview(RefreshLibraryBook(libraryBook)))
		{
			if (FolderHasFullAudiobook(destinationDir) || BooksFolderHasFullAudiobook(libraryBook))
			{
				CleanupPreviewArtifacts(libraryBook, destinationDir);
				RemoveSeparatePreviewFiles(libraryBook);
			}
			return destinationDir;
		}

		File.WriteAllText(Path.Combine(destinationDir, SavedMarkerFileName), libraryBook.Book.AudibleProductId);

		if (libraryBook.IsWishList && libraryBook.IsAudiblePlus)
			await TryAddPlusTitleToLibraryAsync(libraryBook, api);

		return destinationDir;
	}

	public static async Task<int> SaveAllUnsavedAsync(IEnumerable<LibraryBook> libraryBooks, CancellationToken cancellationToken = default)
	{
		var unsaved = GetUnsavedWishlistBooks(libraryBooks);
		var saved = 0;
		foreach (var libraryBook in unsaved)
		{
			cancellationToken.ThrowIfCancellationRequested();
			try
			{
				var current = RefreshLibraryBook(libraryBook);
				if (!ShouldSavePreviewNow(current))
					continue;

				await SaveAsync(current, cancellationToken);
				saved++;
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				Serilog.Log.Logger.Error(ex, "Could not save wishlist files for {@Book}.", libraryBook.LogFriendly());
			}
		}

		return saved;
	}

	/// <summary>
	/// Clicking a saved wishlist title opens its folder. Unsaved titles are saved. Plus titles that are
	/// still on the wishlist also retry adding themselves to the Audible library.
	/// </summary>
	public static async Task<(bool OpenFolder, string? Directory)> HandleClickAsync(LibraryBook libraryBook, CancellationToken cancellationToken = default)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		libraryBook = RefreshLibraryBook(libraryBook);

		if (IsSaved(libraryBook) || FolderHasFullAudiobook(GetSavedDirectory(libraryBook)))
		{
			if (libraryBook.IsWishList && libraryBook.IsAudiblePlus)
			{
				try
				{
					var api = await libraryBook.GetApiAsync();
					await TryAddPlusTitleToLibraryAsync(libraryBook, api);
				}
				catch (Exception ex)
				{
					Serilog.Log.Logger.Warning(ex, "Could not add saved wishlist Plus title {@Book} to the Audible library.", libraryBook.LogFriendly());
				}
			}

			return (true, GetSavedDirectory(libraryBook));
		}

		return (false, await SaveAsync(libraryBook, cancellationToken));
	}

	private static async Task SaveMetadataAsync(LibraryBook libraryBook, string destinationDir, AudibleApi.Common.Item? item, CancellationToken cancellationToken)
	{
		if (!Configuration.Instance.SaveMetadataToFile)
			return;

		if (item?.SourceJson is not JObject sourceJson || DownloadDecryptBook.CatalogProductIsEmpty(sourceJson))
		{
			Serilog.Log.Logger.Warning("Audible's catalog holds no details for wishlist title {@Book}, so no metadata file was written.", libraryBook.LogFriendly());
			return;
		}

		var metadataPath = AudibleFileStorage.Audio.GetCustomDirFilename(
			libraryBook,
			destinationDir,
			extension: ".metadata.json",
			returnFirstExisting: Configuration.Instance.OverwriteExisting);

		cancellationToken.ThrowIfCancellationRequested();
		ApplyPreviewTitle(sourceJson);
		AtomicFileWriter.WriteAllText(metadataPath, sourceJson.ToString());
	}

	private static void SaveCoverArt(LibraryBook libraryBook, string destinationDir, CancellationToken cancellationToken)
	{
		if (!Configuration.Instance.DownloadCoverArt)
			return;

		var picId = libraryBook.Book.PictureLarge ?? libraryBook.Book.PictureId;
		if (picId is null)
			return;

		var coverPath = AudibleFileStorage.Audio.GetCustomDirFilename(
			libraryBook,
			destinationDir,
			extension: ".jpg",
			returnFirstExisting: Configuration.Instance.OverwriteExisting);

		if (File.Exists(coverPath))
			FileUtility.SaferDelete(coverPath);

		var picBytes = PictureStorage.GetPictureSynchronously(new(picId, PictureSize.Native), cancellationToken);
		if (picBytes.Length > 0)
			FileUtility.WriteAllBytesAtomic(coverPath, picBytes);
	}

	private static async Task SaveSampleAsync(LibraryBook libraryBook, string destinationDir, AudibleApi.Common.Item? item, CancellationToken cancellationToken)
	{
		if (item?.SampleUrl is not Uri sampleUrl)
			return;

		var extension = Path.GetExtension(sampleUrl.AbsolutePath);
		if (string.IsNullOrWhiteSpace(extension))
			extension = ".mp3";

		var samplePath = AudibleFileStorage.Audio.GetCustomDirFilename(
			libraryBook,
			destinationDir,
			extension: ".sample" + extension,
			returnFirstExisting: Configuration.Instance.OverwriteExisting);

		try
		{
			using var response = await SampleClient.GetAsync(sampleUrl, cancellationToken);
			response.EnsureSuccessStatusCode();
			var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
			FileUtility.WriteAllBytesAtomic(samplePath, bytes);
			TagPreviewAudio(samplePath, libraryBook.Book.Title);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Serilog.Log.Logger.Warning(ex, "Could not download the sample for wishlist title {@Book}.", libraryBook.LogFriendly());
		}
	}

	/// <summary>
	/// Prefix a title for Audiobookshelf without changing the library database title.
	/// </summary>
	internal static string PreviewTitle(string? title)
	{
		title ??= "";
		return title.StartsWith(PreviewTitlePrefix, StringComparison.OrdinalIgnoreCase)
			? title
			: PreviewTitlePrefix + title;
	}

	internal static void ApplyPreviewTitle(JObject metadata)
	{
		foreach (var name in new[] { "title", "Title" })
		{
			if (metadata[name]?.Type == JTokenType.String)
				metadata[name] = PreviewTitle(metadata.Value<string>(name));
		}
	}

	internal static void StripPreviewTitle(JObject metadata)
	{
		foreach (var name in new[] { "title", "Title" })
		{
			if (metadata[name]?.Type != JTokenType.String)
				continue;

			var title = metadata.Value<string>(name) ?? "";
			if (title.StartsWith(PreviewTitlePrefix, StringComparison.OrdinalIgnoreCase))
				metadata[name] = title[PreviewTitlePrefix.Length..];
		}
	}

	internal static void TagPreviewAudio(string audioPath, string? bookTitle)
	{
		if (!File.Exists(audioPath))
			return;

		var previewTitle = PreviewTitle(bookTitle);
		var extension = Path.GetExtension(audioPath);

		try
		{
			if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
				TagMp3(audioPath, previewTitle);
			else if (extension.Equals(".m4b", StringComparison.OrdinalIgnoreCase)
				|| extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase)
				|| extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
				TagMp4(audioPath, previewTitle);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Could not write the preview title tag to {AudioPath}.", audioPath);
		}
	}

	/// <summary>
	/// After a full audiobook download, remove leftover wishlist preview files and strip any
	/// <c>Preview:</c> title left in metadata so Audiobookshelf sees the real book.
	/// </summary>
	public static void CleanupPreviewArtifacts(LibraryBook libraryBook, string? destinationDir = null)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		destinationDir ??= GetSavedDirectory(libraryBook);
		if (string.IsNullOrWhiteSpace(destinationDir) || !Directory.Exists(destinationDir))
			return;

		foreach (var sample in Directory.EnumerateFiles(destinationDir, "*.sample.*"))
			FileUtility.SaferDelete(sample);

		var marker = Path.Combine(destinationDir, SavedMarkerFileName);
		if (File.Exists(marker))
			FileUtility.SaferDelete(marker);

		var metadataFiles = Directory.EnumerateFiles(destinationDir, "*.metadata.json").ToList();
		var hasNonPreviewMetadata = metadataFiles.Any(path =>
		{
			try { return !HasPreviewTitle(JObject.Parse(File.ReadAllText(path))); }
			catch { return false; }
		});

		foreach (var metadataPath in metadataFiles)
		{
			try
			{
				var metadata = JObject.Parse(File.ReadAllText(metadataPath));
				if (!HasPreviewTitle(metadata))
					continue;

				// A numbered leftover such as "(2).metadata.json" is a preview file written beside
				// the real book. Delete that leftover. Keep the canonical file and strip its prefix
				// so Audiobookshelf sees the real title.
				if (hasNonPreviewMetadata && IsNumberedDuplicate(metadataPath))
				{
					FileUtility.SaferDelete(metadataPath);
					continue;
				}

				StripPreviewTitle(metadata);
				AtomicFileWriter.WriteAllText(metadataPath, metadata.ToString());
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Warning(ex, "Could not strip the preview title from {MetadataPath}.", metadataPath);
			}
		}
	}

	/// <summary>
	/// After a full download, delete Libation's preview files from the Wishlist folder beside Books
	/// and remove empty folders that leaves behind. Never touches the Wishlist root or anything
	/// outside this book's preview folder.
	/// </summary>
	public static void RemoveSeparatePreviewFiles(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		string previewRoot;
		string previewDir;
		try
		{
			previewRoot = AudioFileStorageExt.GetPreviewRootDirectory();
			previewDir = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(libraryBook);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Could not clean preview files for {@Book} because the preview folder is not available.", libraryBook.LogFriendly());
			return;
		}

		if (!Directory.Exists(previewDir) || !IsSameOrUnder(previewDir, previewRoot))
			return;

		foreach (var sample in Directory.EnumerateFiles(previewDir, "*.sample.*"))
			FileUtility.SaferDelete(sample);

		var marker = Path.Combine(previewDir, SavedMarkerFileName);
		if (File.Exists(marker))
			FileUtility.SaferDelete(marker);

		// A template can resolve the preview folder and the full-book folder to the same place.
		// In that case only preview leftovers are removed; cover, metadata, and audio stay.
		if (PreviewFolderSharesFullBookFiles(libraryBook, previewDir))
		{
			CleanupPreviewArtifacts(libraryBook, previewDir);
			return;
		}

		DeleteLibationPreviewFile(libraryBook, previewDir, ".jpg");
		DeleteLibationPreviewFile(libraryBook, previewDir, ".metadata.json");

		foreach (var metadataPath in Directory.EnumerateFiles(previewDir, "*.metadata.json"))
		{
			try
			{
				if (HasPreviewTitle(JObject.Parse(File.ReadAllText(metadataPath))))
					FileUtility.SaferDelete(metadataPath);
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Debug(ex, "Could not inspect {MetadataPath} while removing preview files.", metadataPath);
			}
		}

		DeleteEmptyPreviewFolders(previewDir, previewRoot);
	}

	private static bool PreviewFolderSharesFullBookFiles(LibraryBook libraryBook, string previewDir)
	{
		if (FolderHasFullAudiobook(previewDir))
			return true;

		try
		{
			var booksDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
			return PathsEqual(previewDir, booksDir);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not compare the preview folder with the Books folder for {@Book}.", libraryBook.LogFriendly());
			return false;
		}
	}

	private static void DeleteLibationPreviewFile(LibraryBook libraryBook, string previewDir, string extension)
	{
		try
		{
			var canonical = AudibleFileStorage.Audio.GetCustomDirFilename(libraryBook, previewDir, extension, returnFirstExisting: true);
			if (File.Exists(canonical))
				FileUtility.SaferDelete(canonical);

			var stem = Path.GetFileNameWithoutExtension(canonical);
			if (extension.Equals(".metadata.json", StringComparison.OrdinalIgnoreCase))
				stem = Path.GetFileNameWithoutExtension(stem);

			foreach (var duplicate in Directory.EnumerateFiles(previewDir, $"{stem} (*)*{extension}"))
				FileUtility.SaferDelete(duplicate);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not delete preview {Extension} files in {Directory}.", extension, previewDir);
		}
	}

	private static void DeleteEmptyPreviewFolders(string previewDir, string previewRoot)
	{
		var current = Path.GetFullPath(previewDir);
		var root = Path.GetFullPath(previewRoot);

		while (!string.IsNullOrWhiteSpace(current)
			&& IsSameOrUnder(current, root)
			&& !PathsEqual(current, root))
		{
			if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any())
				return;

			try
			{
				Directory.Delete(current);
			}
			catch (Exception ex)
			{
				Serilog.Log.Logger.Debug(ex, "Could not remove empty preview folder {Directory}.", current);
				return;
			}

			current = Path.GetDirectoryName(current) ?? "";
		}
	}

	private static bool IsSameOrUnder(string path, string root)
	{
		var fullPath = Path.GetFullPath(path);
		var fullRoot = Path.GetFullPath(root);
		if (PathsEqual(fullPath, fullRoot))
			return true;

		var prefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
		return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}

	private static bool PathsEqual(string left, string right)
		=> string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

	internal static bool HasPreviewTitle(JObject metadata)
	{
		foreach (var name in new[] { "title", "Title" })
		{
			if (metadata[name]?.Type == JTokenType.String
				&& (metadata.Value<string>(name) ?? "").StartsWith(PreviewTitlePrefix, StringComparison.OrdinalIgnoreCase))
				return true;
		}

		return false;
	}

	private static bool IsFullAudiobookFile(string path)
	{
		var fileName = Path.GetFileName(path);
		if (fileName.Contains(".sample.", StringComparison.OrdinalIgnoreCase))
			return false;

		var extension = Path.GetExtension(path);
		return FullAudiobookExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
	}

	private static bool IsNumberedDuplicate(string path)
	{
		var name = Path.GetFileNameWithoutExtension(path);
		if (name.EndsWith(".metadata", StringComparison.OrdinalIgnoreCase))
			name = name[..^".metadata".Length];

		return name.Length > 3 && name[^1] == ')' && name.Contains(" (");
	}

	private static void TagMp3(string audioPath, string previewTitle)
	{
		Id3Tag? tag;
		using (var read = File.OpenRead(audioPath))
			tag = Id3Tag.Create(read);

		if (tag is null)
		{
			var audio = File.ReadAllBytes(audioPath);
			var header = new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, 0 };
			File.WriteAllBytes(audioPath, [.. header, .. audio]);
			using var created = File.OpenRead(audioPath);
			tag = Id3Tag.Create(created);
		}

		if (tag is null)
			return;

		var titleFrame = tag.Children.OfType<TEXTFrame>().FirstOrDefault(f => f.Header is FrameHeader header && header.Identifier == "TIT2");
		if (titleFrame is null)
			tag.Add(TEXTFrame.Create(tag, "TIT2", previewTitle));
		else
			titleFrame.Text = PreviewTitle(titleFrame.Text);

		using var write = File.Open(audioPath, FileMode.Open, FileAccess.ReadWrite);
		tag.Save(write);
	}

	private static void TagMp4(string audioPath, string previewTitle)
	{
		using var file = new Mpeg4File(audioPath, FileAccess.ReadWrite, FileShare.None);
		file.MetadataItems.Title = PreviewTitle(file.MetadataItems.Title ?? previewTitle);
		file.SaveAsync(false, null, CancellationToken.None).GetAwaiter().GetResult();
	}

	private static async Task TryAddPlusTitleToLibraryAsync(LibraryBook libraryBook, Api api)
	{
		try
		{
			if (!await api.AddItemToLibraryAsync(libraryBook.Book.AudibleProductId))
			{
				Serilog.Log.Logger.Information("Audible did not add wishlist Plus title {@Book} to the library.", libraryBook.LogFriendly());
				return;
			}

			AudibleApi.Common.Item? item = null;
			for (var tryCount = 0; tryCount < WishlistScan.LibraryPollAttempts && item is null; tryCount++)
			{
				await Task.Delay(WishlistScan.LibraryPollDelay);
				item = await api.GetLibraryBookAsync(libraryBook.Book.AudibleProductId, LibraryOptions.ResponseGroupOptions.ALL_OPTIONS);
			}

			if (item is null)
			{
				Serilog.Log.Logger.Warning("Added wishlist Plus title {@Book} to the Audible library, but the library has not listed it yet.", libraryBook.LogFriendly());
				return;
			}

			await LibraryCommands.ImportSingleToDbAsync(item, libraryBook.Account, libraryBook.Book.Locale);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Warning(ex, "Could not add wishlist Plus title {@Book} to the Audible library.", libraryBook.LogFriendly());
		}
	}
}
