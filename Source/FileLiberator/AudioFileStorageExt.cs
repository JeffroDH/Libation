using AaxDecrypter;
using DataLayer;
using LibationFileManager;
using LibationFileManager.Templates;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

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

		return GetDestinationDirectory(libraryBook, books, config, isPreviewSave: false);
	}

	/// <summary>
	/// Folder for wishlist and unavailable Plus preview files. When the folder template uses
	/// <c>&lt;if wishlist-&gt;</c>, the path is resolved under Books with that condition true.
	/// Otherwise previews go to a <c>Wishlist</c> folder next to Books.
	/// </summary>
	public static string GetPreviewDestinationDirectory(this AudioFileStorage storage, LibraryBook libraryBook, Configuration? config = null)
	{
		config ??= Configuration.Instance;
		if (FolderTemplateUsesWishlistCondition(config))
		{
			if (AudibleFileStorage.BooksDirectory is not { } books)
				throw new InvalidOperationException("Books directory is not set.");
			return GetDestinationDirectory(libraryBook, books, config, isPreviewSave: true);
		}

		return GetDestinationDirectory(libraryBook, GetPreviewRootDirectory(), config, isPreviewSave: true);
	}

	public static bool FolderTemplateUsesWishlistCondition(Configuration? config = null)
		=> WishlistConditionRegex.IsMatch((config ?? Configuration.Instance).FolderTemplate);

	private static readonly Regex WishlistConditionRegex = new(@"<\s*!?if\s*wishlist\s*->", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

	/// <summary>
	/// Root used when tidying preview folders. With the wishlist template tag, that is the Books
	/// folder. Otherwise it is the <c>Wishlist</c> folder beside Books.
	/// </summary>
	public static string GetPreviewRootDirectory()
	{
		if (AudibleFileStorage.BooksDirectory is not { } books)
			throw new InvalidOperationException("Books directory is not set.");

		if (FolderTemplateUsesWishlistCondition())
			return books;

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

	private static string GetDestinationDirectory(LibraryBook libraryBook, string rootDirectory, Configuration? config, bool isPreviewSave)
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
					var parentDto = seriesParent.ToDto();
					parentDto.IsPreviewSave = isPreviewSave;
					return GetFolderTemplate(config).GetFilename(parentDto, rootDirectory, "");
				}
			}
		}

		var dto = libraryBook.ToDto();
		dto.IsPreviewSave = isPreviewSave;
		return GetFolderTemplate(config).GetFilename(dto, rootDirectory, "");
	}

	private static Templates.FolderTemplate GetFolderTemplate(Configuration config)
		=> Templates.GetTemplate<Templates.FolderTemplate>(config.FolderTemplate);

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
