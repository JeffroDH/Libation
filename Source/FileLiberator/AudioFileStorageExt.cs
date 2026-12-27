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
	/// Folder for wishlist and unavailable Plus preview files. Always a <c>Wishlist</c> folder next
	/// to Books, using the same naming templates as the Books folder.
	/// </summary>
	public static string GetPreviewDestinationDirectory(this AudioFileStorage storage, LibraryBook libraryBook, Configuration? config = null)
		=> GetDestinationDirectory(libraryBook, GetPreviewRootDirectory(), config);

	/// <summary>
	/// Root folder for preview saves: <c>Wishlist</c> beside the Books folder. Created when needed.
	/// If Books is a drive root and has no parent, <c>Wishlist</c> is created inside Books instead.
	/// </summary>
	public static string GetPreviewRootDirectory()
	{
		if (AudibleFileStorage.BooksDirectory is not { } books)
			throw new InvalidOperationException("Books directory is not set.");

		var previewRoot = ResolvePreviewRootPath(books);
		try
		{
			if (FileManager.DirectoryCreator.IsNotResponding(previewRoot))
				throw new IOException($"The Wishlist folder is not responding: {previewRoot}");

			return FileManager.DirectoryCreator.Create(previewRoot);
		}
		catch (Exception ex) when (ex is not InvalidOperationException)
		{
			throw new InvalidOperationException($"The Wishlist folder is not available: {previewRoot}", ex);
		}
	}

	/// <summary>
	/// Preview root for a Books path, without creating the folder. A drive-root Books folder has
	/// no sibling, so Wishlist is placed inside Books in that case.
	/// </summary>
	internal static string ResolvePreviewRootPath(string booksDirectory)
	{
		var booksPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(booksDirectory));
		var parent = Path.GetDirectoryName(booksPath);
		if (string.IsNullOrEmpty(parent) || string.Equals(parent, booksPath, StringComparison.OrdinalIgnoreCase))
			return Path.Combine(booksPath, "Wishlist");

		return Path.Combine(parent, "Wishlist");
	}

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
