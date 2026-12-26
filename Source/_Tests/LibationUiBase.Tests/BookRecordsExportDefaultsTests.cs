using DataLayer;
using FileLiberator;
using FileManager;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace LibationUiBase.Tests;

/// <summary>
/// Defaults for the manual Clips and Bookmarks export dialog: the book's automatic records folder and
/// the configured file format (issue #1396).
/// </summary>
[TestClass]
[DoNotParallelize]
public class BookRecordsExportDefaultsTests
{
	private string tempLibationFiles = string.Empty;
	private string booksDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		tempLibationFiles = Path.Combine(Path.GetTempPath(), $"libation-records-defaults-tests-{Guid.NewGuid():N}");
		booksDir = Path.Combine(tempLibationFiles, "Books");
		Directory.CreateDirectory(booksDir);

		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempLibationFiles);
		var config = Configuration.CreateMockInstance();
		config.Books = booksDir;

		// The naming templates read a book's account nickname from here.
		AudibleUtilities.AudibleApiStorage.EnsureAccountsSettingsFileExists();

		// Each test uses its own Books directory, so the cached file list has to be rebuilt against it.
		AudibleFileStorage.Audio.Refresh();
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);

		try
		{
			Directory.Delete(tempLibationFiles, recursive: true);
		}
		catch (IOException)
		{
			// A leftover temp directory is not worth failing a test over.
		}
	}

	private static string Normalize(string path)
		=> path.StartsWith(@"\\?\") ? path[4..] : path;

	[TestMethod]
	public void each_configured_format_maps_to_its_extension_and_filter_index()
	{
		Assert.AreEqual("xlsx", BookRecordsExportDefaults.GetExtension(Configuration.ClipBookmarkFormat.Xlsx));
		Assert.AreEqual("csv", BookRecordsExportDefaults.GetExtension(Configuration.ClipBookmarkFormat.CSV));
		Assert.AreEqual("json", BookRecordsExportDefaults.GetExtension(Configuration.ClipBookmarkFormat.Json));

		// WinForms FilterIndex is 1-based and follows the order the filter string lists the formats.
		Assert.AreEqual(1, BookRecordsExportDefaults.GetFilterIndex(Configuration.ClipBookmarkFormat.Xlsx));
		Assert.AreEqual(2, BookRecordsExportDefaults.GetFilterIndex(Configuration.ClipBookmarkFormat.CSV));
		Assert.AreEqual(3, BookRecordsExportDefaults.GetFilterIndex(Configuration.ClipBookmarkFormat.Json));
	}

	[TestMethod]
	public void default_format_is_excel_until_the_automatic_download_is_turned_on()
	{
		var config = Configuration.Instance;
		Assert.AreEqual(Configuration.ClipBookmarkFormat.Xlsx, BookRecordsExportDefaults.GetDefaultFormat(config));

		config.DownloadClipsBookmarks = true;
		config.ClipsBookmarksFileFormat = Configuration.ClipBookmarkFormat.Json;
		Assert.AreEqual(Configuration.ClipBookmarkFormat.Json, BookRecordsExportDefaults.GetDefaultFormat(config));
	}

	[TestMethod]
	[DataRow("notes.xlsx", Configuration.ClipBookmarkFormat.Xlsx)]
	[DataRow("notes.JSON", Configuration.ClipBookmarkFormat.Json)]
	[DataRow("Vol. 2 - Records", null)]
	public void written_format_follows_the_file_extension(string fileName, Configuration.ClipBookmarkFormat? expected)
		=> Assert.AreEqual(expected, BookRecordsExportDefaults.GetFormat(fileName));

	[TestMethod]
	// The suggestion was kept and CSV was picked.
	[DataRow("Vol. 2 - Records.xlsx", true, "Vol. 2 - Records.csv", Configuration.ClipBookmarkFormat.CSV)]
	[DataRow("Vol. 2 - Records.xlsx", false, "Vol. 2 - Records.xlsx", Configuration.ClipBookmarkFormat.Xlsx)]
	// The user typed a name with a dot but no extension.
	[DataRow("Vol. 2 clips", true, "Vol. 2 clips.csv", Configuration.ClipBookmarkFormat.CSV)]
	[DataRow("Vol. 2 clips", false, "Vol. 2 clips", Configuration.ClipBookmarkFormat.CSV)]
	// The user typed an extension.
	[DataRow("mine.json", true, "mine.json", Configuration.ClipBookmarkFormat.Json)]
	public void picked_format_applies_unless_the_user_typed_an_extension(string selected, bool canRename, string expectedName, Configuration.ClipBookmarkFormat expectedFormat)
		=> Assert.AreEqual((expectedName, expectedFormat),
			BookRecordsExportDefaults.ResolveTarget(selected, "Vol. 2 - Records.xlsx", Configuration.ClipBookmarkFormat.CSV, canRename));

	[TestMethod]
	[DataRow("Plain", "Plain - Records.xlsx")]
	[DataRow("Saga Vol. 2", "Saga Vol. 2 - Records.xlsx")]
	public void suggested_name_has_the_extension(string title, string expected)
		=> Assert.AreEqual(expected, BookRecordsExportDefaults.GetSuggestedFileName(
			MockLibraryBook.CreateBook(title: title, subtitle: ""), Configuration.ClipBookmarkFormat.Xlsx, Configuration.Instance));

	[TestMethod]
	public void suggested_name_has_no_characters_windows_refuses()
	{
		Configuration.Instance.ReplacementCharacters = ReplacementCharacters.Default(ntfs: true);

		Assert.AreEqual("What？ 1∕2_ A Mystery - Records.xlsx", BookRecordsExportDefaults.GetSuggestedFileName(
			MockLibraryBook.CreateBook(title: "What? 1/2", subtitle: "A Mystery"), Configuration.ClipBookmarkFormat.Xlsx, Configuration.Instance));
	}

	[TestMethod]
	public void default_directory_is_the_books_automatic_records_folder_when_it_exists()
	{
		var libraryBook = MockLibraryBook.CreateBook(title: "Already Downloaded", subtitle: "");
		var automaticDirectory = Normalize(AudibleFileStorage.Audio.GetDestinationDirectory(libraryBook, Configuration.Instance));
		Directory.CreateDirectory(automaticDirectory);

		Assert.AreNotEqual(Normalize(booksDir), automaticDirectory, "test set-up: the book should have its own folder");

		Assert.AreEqual(automaticDirectory, BookRecordsExportDefaults.GetDefaultDirectory(libraryBook));
	}

	[TestMethod]
	public void default_directory_is_where_the_audio_file_is_when_the_template_points_elsewhere()
	{
		var libraryBook = MockLibraryBook.CreateBook(title: "Moved Book", subtitle: "");
		var movedTo = Path.Combine(booksDir, "Moved By Hand");
		Directory.CreateDirectory(movedTo);
		File.WriteAllBytes(Path.Combine(movedTo, $"Moved Book [{libraryBook.Book.AudibleProductId}].m4b"), [0]);
		AudibleFileStorage.Audio.Refresh();

		Assert.AreEqual(Normalize(movedTo), BookRecordsExportDefaults.GetDefaultDirectory(libraryBook));
	}

	[TestMethod]
	public void default_directory_falls_back_to_books_directory_when_the_book_folder_does_not_exist()
	{
		var libraryBook = MockLibraryBook.CreateBook(title: "Not Downloaded Yet", subtitle: "");

		Assert.AreEqual(Normalize(booksDir), BookRecordsExportDefaults.GetDefaultDirectory(libraryBook));
	}

	[TestMethod]
	public void default_directory_is_null_when_books_directory_is_not_configured()
	{
		// A fresh mock config has no Books directory set.
		Configuration.CreateMockInstance();
		var libraryBook = MockLibraryBook.CreateBook(title: "No Books Directory", subtitle: "");

		Assert.IsNull(BookRecordsExportDefaults.GetDefaultDirectory(libraryBook));
	}
}