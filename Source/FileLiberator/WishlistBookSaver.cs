using ApplicationServices;
using AudibleApi;
using DataLayer;
using Dinah.Core;
using Dinah.Core.IO;
using FileManager;
using LibationFileManager;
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

	private static readonly HttpClient SampleClient = new();

	public static bool IsSaved(LibraryBook libraryBook)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));
		if (!libraryBook.IsWishList)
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
			return AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Debug(ex, "Could not resolve the wishlist folder for {@Book}.", libraryBook.LogFriendly());
			return null;
		}
	}

	public static IReadOnlyList<LibraryBook> GetUnsavedWishlistBooks(IEnumerable<LibraryBook> libraryBooks)
		=> libraryBooks.Where(lb => lb.IsWishList && !IsSaved(lb)).ToList();

	public static async Task<string> SaveAsync(LibraryBook libraryBook, CancellationToken cancellationToken = default)
	{
		ArgumentValidator.EnsureNotNull(libraryBook, nameof(libraryBook));

		if (!libraryBook.IsWishList)
			throw new InvalidOperationException("Only wishlist titles can be saved with the wishlist action.");

		var destinationDir = AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance);
		Directory.CreateDirectory(destinationDir);

		var api = await libraryBook.GetApiAsync();
		var item = await api.GetCatalogProductAsync(libraryBook.Book.AudibleProductId, CatalogOptions.ResponseGroupOptions.ALL_OPTIONS);

		await SaveMetadataAsync(libraryBook, destinationDir, item, cancellationToken);
		SaveCoverArt(libraryBook, destinationDir, cancellationToken);
		await SaveSampleAsync(libraryBook, destinationDir, item, cancellationToken);
		File.WriteAllText(Path.Combine(destinationDir, SavedMarkerFileName), libraryBook.Book.AudibleProductId);

		if (libraryBook.IsAudiblePlus)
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
				await SaveAsync(libraryBook, cancellationToken);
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

		if (IsSaved(libraryBook))
		{
			if (libraryBook.IsAudiblePlus)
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
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Serilog.Log.Logger.Warning(ex, "Could not download the sample for wishlist title {@Book}.", libraryBook.LogFriendly());
		}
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
