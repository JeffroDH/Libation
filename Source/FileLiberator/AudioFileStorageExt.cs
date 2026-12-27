using AaxDecrypter;
using DataLayer;
using LibationFileManager;
using LibationFileManager.Templates;
using System;
using System.IO;
using System.Linq;

namespace FileLiberator;

public static class AudioFileStorageExt
{
	/// <summary>
	/// DownloadDecryptBook:
	/// File path for where to move files into.
	/// Path: directory nested inside of Books directory
	/// File name: n/a
	/// </summary>
	public static string GetDestinationDirectory(this AudioFileStorage _, LibraryBook libraryBook, Configuration? config = null)
	{
		if (AudibleFileStorage.BooksDirectory is not { } books)
			throw new InvalidOperationException("Books directory is not set.");

		return GetDestinationDirectory(libraryBook, books, config);
	}

	/// <summary>
	/// Folder for wishlist and unavailable Plus preview files. Uses
	/// <see cref="Configuration.WishlistPreviewFolder"/> when that setting is filled in, otherwise
	/// the Books folder. A configured preview folder that cannot be used fails instead of falling
	/// back to Books.
	/// </summary>
	public static string GetPreviewDestinationDirectory(this AudioFileStorage storage, LibraryBook libraryBook, Configuration? config = null)
		=> GetDestinationDirectory(libraryBook, GetPreviewRootDirectory(config), config);

	/// <summary>
	/// Root folder for preview saves. Empty <see cref="Configuration.WishlistPreviewFolder"/> means Books.
	/// </summary>
	public static string GetPreviewRootDirectory(Configuration? config = null)
	{
		config ??= Configuration.Instance;
		var custom = config.WishlistPreviewFolder;
		if (string.IsNullOrWhiteSpace(custom))
		{
			if (AudibleFileStorage.BooksDirectory is not { } books)
				throw new InvalidOperationException("Books directory is not set.");
			return books;
		}

		try
		{
			if (FileManager.DirectoryCreator.IsNotResponding(custom))
				throw new IOException($"The preview folder is not responding: {custom}");

			return FileManager.DirectoryCreator.Create(custom);
		}
		catch (Exception ex) when (ex is not InvalidOperationException)
		{
			throw new InvalidOperationException($"The preview folder is not available: {custom}", ex);
		}
	}

	public static bool UsesSeparatePreviewFolder(Configuration? config = null)
		=> !string.IsNullOrWhiteSpace((config ?? Configuration.Instance).WishlistPreviewFolder);

	private static string GetDestinationDirectory(LibraryBook libraryBook, string rootDirectory, Configuration? config)
	{
		config ??= Configuration.Instance;
		if (libraryBook.Book.IsEpisodeChild() && config.SavePodcastsToParentFolder)
		{
			var series = libraryBook.Book.SeriesLink.SingleOrDefault();
			if (series is not null)
			{
				LibraryBook? seriesParent = ApplicationServices.DbContexts.GetLibraryBook_Flat_NoTracking(
					series.Series.AudibleSeriesId,
					account: libraryBook.Account);
				if (seriesParent is not null)
				{
					return Templates.Folder.GetFilename(seriesParent.ToDto(), rootDirectory, "");
				}
			}
		}
		return Templates.Folder.GetFilename(libraryBook.ToDto(), rootDirectory, "");
	}

	/// <summary>
	/// A file name from the file template, directly under the Books directory rather than in the book's own
	/// folder. Only the "save a copy of the cover art" dialogs use this, and only for the name they suggest.
	/// </summary>
	public static string GetBooksDirectoryFilename(this AudioFileStorage _, LibraryBook libraryBook, string extension, bool returnFirstExisting = false)
		=> AudibleFileStorage.BooksDirectory is { } books ? Templates.File.GetFilename(libraryBook.ToDto(), books, extension, null, returnFirstExisting)
		: throw new InvalidOperationException("Books directory is not set.");

	/// <summary>
	/// A file name from the file template, in a directory the caller has already chosen.
	/// </summary>
	public static string GetCustomDirFilename(this AudioFileStorage _, LibraryBook libraryBook, string dirFullPath, string extension, MultiConvertFileProperties? partProperties = null, bool returnFirstExisting = false)
		=> partProperties is null ? Templates.File.GetFilename(libraryBook.ToDto(), dirFullPath, extension, returnFirstExisting: returnFirstExisting)
		: Templates.ChapterFile.GetFilename(libraryBook.ToDto(), partProperties, dirFullPath, extension, returnFirstExisting: returnFirstExisting);
}
