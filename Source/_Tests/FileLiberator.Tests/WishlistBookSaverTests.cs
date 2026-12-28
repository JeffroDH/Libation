using DataLayer;
using FileLiberator;
using FileManager;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Mpeg4Lib.ID3;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FileLiberator.Tests;

[TestClass]
[DoNotParallelize]
public class WishlistBookSaverTests
{
	private string tempLibationFiles = string.Empty;
	private string booksDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		tempLibationFiles = Path.Combine(Path.GetTempPath(), $"libation-wishlist-save-tests-{Guid.NewGuid():N}");
		booksDir = Path.Combine(tempLibationFiles, "Books");
		Directory.CreateDirectory(booksDir);

		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, tempLibationFiles);
		var config = Configuration.CreateMockInstance();
		config.Books = booksDir;
		AudibleUtilities.AudibleApiStorage.EnsureAccountsSettingsFileExists();
		AudibleFileStorage.Audio.Refresh();
	}

	[TestCleanup]
	public void Cleanup()
	{
		WishlistBookSaver.CurrentLibraryBookLookup = null;
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, null);
		try { Directory.Delete(tempLibationFiles, recursive: true); }
		catch (IOException) { }
	}

	[TestMethod]
	public void unsaved_wishlist_titles_are_not_treated_as_saved()
	{
		var wish = Book("B0WISH0001", wishlist: true);
		Assert.IsFalse(WishlistBookSaver.IsSaved(wish));
	}

	[TestMethod]
	public void saved_state_follows_files_on_disk_and_clears_when_they_are_deleted()
	{
		var wish = Book("B0WISH0001", wishlist: true);
		var directory = WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName), wish.Book.AudibleProductId);

		Assert.IsTrue(WishlistBookSaver.IsSaved(wish));

		Directory.Delete(directory, recursive: true);
		Assert.IsFalse(WishlistBookSaver.IsSaved(wish));
	}

	[TestMethod]
	public async Task clicking_a_saved_wishlist_title_opens_the_folder_instead_of_saving_again()
	{
		var wish = Book("B0WISH0001", wishlist: true);
		var directory = WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(directory);
		var marker = Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName);
		File.WriteAllText(marker, "original");
		var written = File.GetLastWriteTimeUtc(marker);

		var (openFolder, openedDirectory) = await WishlistBookSaver.HandleClickAsync(wish);

		Assert.IsTrue(openFolder);
		Assert.AreEqual(directory, openedDirectory);
		Assert.AreEqual("original", File.ReadAllText(marker));
		Assert.AreEqual(written, File.GetLastWriteTimeUtc(marker));
	}

	[TestMethod]
	public void bulk_save_selects_only_unsaved_wishlist_titles()
	{
		var owned = Book("B0OWNED001", wishlist: false);
		var unsaved = Book("B0WISH0001", wishlist: true);
		var saved = Book("B0WISH0002", wishlist: true);
		var directory = WishlistBookSaver.GetSavedDirectory(saved)!;
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName), saved.Book.AudibleProductId);

		var selected = WishlistBookSaver.GetUnsavedWishlistBooks([owned, unsaved, saved]);

		CollectionAssert.AreEqual(new[] { "B0WISH0001" }, selected.Select(lb => lb.Book.AudibleProductId).ToArray());
	}

	[TestMethod]
	public void unavailable_former_plus_titles_qualify_only_when_wishlist_scanning_is_on()
	{
		var formerPlus = Book("B0PLUS0001", wishlist: false, plus: true, absent: true);
		var purchasedAbsent = Book("B0OWNED001", wishlist: false, plus: false, absent: true);
		var availablePlus = Book("B0PLUS0002", wishlist: false, plus: true, absent: false);
		var downloadedPlus = Book("B0PLUS0003", wishlist: false, plus: true, absent: true, status: LiberatedStatus.Liberated);

		Configuration.Instance.ScanWishlist = false;
		Assert.IsFalse(WishlistBookSaver.CanSavePreview(formerPlus));

		Configuration.Instance.ScanWishlist = true;
		Assert.IsTrue(WishlistBookSaver.CanSavePreview(formerPlus));
		Assert.IsFalse(WishlistBookSaver.CanSavePreview(purchasedAbsent));
		Assert.IsFalse(WishlistBookSaver.CanSavePreview(availablePlus));
		Assert.IsFalse(WishlistBookSaver.CanSavePreview(downloadedPlus));
		Assert.IsFalse(formerPlus.Downloadable);
		Assert.IsFalse(formerPlus.NeedsBookDownload);
	}

	[TestMethod]
	public void bulk_save_includes_unsaved_unavailable_former_plus_titles()
	{
		Configuration.Instance.ScanWishlist = true;
		var formerPlus = Book("B0PLUS0001", wishlist: false, plus: true, absent: true);
		var wish = Book("B0WISH0001", wishlist: true);
		var owned = Book("B0OWNED001", wishlist: false);

		var selected = WishlistBookSaver.GetUnsavedWishlistBooks([formerPlus, wish, owned]);

		CollectionAssert.AreEquivalent(new[] { "B0PLUS0001", "B0WISH0001" }, selected.Select(lb => lb.Book.AudibleProductId).ToArray());
	}

	[TestMethod]
	public async Task clicking_a_saved_unavailable_plus_title_opens_the_folder_instead_of_saving_again()
	{
		Configuration.Instance.ScanWishlist = true;
		var formerPlus = Book("B0PLUS0001", wishlist: false, plus: true, absent: true);
		var directory = WishlistBookSaver.GetSavedDirectory(formerPlus)!;
		Directory.CreateDirectory(directory);
		var marker = Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName);
		File.WriteAllText(marker, "original");

		var (openFolder, openedDirectory) = await WishlistBookSaver.HandleClickAsync(formerPlus);

		Assert.IsTrue(openFolder);
		Assert.AreEqual(directory, openedDirectory);
		Assert.AreEqual("original", File.ReadAllText(marker));
	}

	[TestMethod]
	public void a_plus_title_that_becomes_available_again_is_a_normal_download()
	{
		Configuration.Instance.ScanWishlist = true;
		var returned = Book("B0PLUS0001", wishlist: false, plus: true, absent: false);

		Assert.IsFalse(WishlistBookSaver.CanSavePreview(returned));
		Assert.IsTrue(returned.Downloadable);
		Assert.IsTrue(returned.NeedsBookDownload);
	}

	[TestMethod]
	public void preview_title_is_prefixed_once()
	{
		Assert.AreEqual("Preview: The Hobbit", WishlistBookSaver.PreviewTitle("The Hobbit"));
		Assert.AreEqual("Preview: The Hobbit", WishlistBookSaver.PreviewTitle("Preview: The Hobbit"));
		Assert.AreEqual("preview: The Hobbit", WishlistBookSaver.PreviewTitle("preview: The Hobbit"));
	}

	[TestMethod]
	public void wishlist_metadata_json_gets_a_preview_title_without_changing_the_database_title()
	{
		var book = Book("B0WISH0001", wishlist: true, title: "The Hobbit");
		var metadata = new JObject { ["title"] = book.Book.Title, ["Title"] = book.Book.Title };

		WishlistBookSaver.ApplyPreviewTitle(metadata);

		Assert.AreEqual("Preview: The Hobbit", metadata.Value<string>("title"));
		Assert.AreEqual("Preview: The Hobbit", metadata.Value<string>("Title"));
		Assert.AreEqual("The Hobbit", book.Book.Title);
	}

	[TestMethod]
	public void wishlist_preview_audio_gets_a_preview_title_tag()
	{
		var path = Path.Combine(booksDir, "preview.sample.mp3");
		File.WriteAllBytes(path, [0xFF, 0xFB, 0x90, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

		WishlistBookSaver.TagPreviewAudio(path, "The Hobbit");

		using var stream = File.OpenRead(path);
		var tag = Id3Tag.Create(stream);
		var title = tag?.Children.OfType<TEXTFrame>().FirstOrDefault(f => f.Header is FrameHeader header && header.Identifier == "TIT2")?.Text;
		Assert.AreEqual("Preview: The Hobbit", title);
	}

	[TestMethod]
	public void full_download_cleanup_removes_preview_files_and_unprefixes_metadata()
	{
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var directory = WishlistBookSaver.GetSavedDirectory(book)!;
		Directory.CreateDirectory(directory);

		var sample = Path.Combine(directory, "The Hobbit.sample.mp3");
		var marker = Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName);
		var metadata = Path.Combine(directory, "The Hobbit.metadata.json");
		var fullBook = Path.Combine(directory, "The Hobbit.m4b");
		File.WriteAllBytes(sample, [0xFF, 0xFB, 0x90, 0x00]);
		File.WriteAllText(marker, book.Book.AudibleProductId);
		File.WriteAllText(metadata, """{"title":"Preview: The Hobbit","Title":"Preview: The Hobbit"}""");
		File.WriteAllBytes(fullBook, [0, 1, 2, 3]);

		WishlistBookSaver.CleanupPreviewArtifacts(book, directory);

		Assert.IsFalse(File.Exists(sample));
		Assert.IsFalse(File.Exists(marker));
		Assert.IsTrue(File.Exists(fullBook));
		var rewritten = JObject.Parse(File.ReadAllText(metadata));
		Assert.AreEqual("The Hobbit", rewritten.Value<string>("title"));
		Assert.AreEqual("The Hobbit", rewritten.Value<string>("Title"));
		Assert.AreEqual("The Hobbit", book.Book.Title);
	}

	[TestMethod]
	public void a_stale_wishlist_snapshot_is_skipped_when_the_live_book_is_owned()
	{
		var stale = Book("B0BOTH0001", wishlist: true, title: "To Your Scattered Bodies Go");
		var owned = Book("B0BOTH0001", wishlist: false, title: "To Your Scattered Bodies Go");
		owned.Book.UserDefinedItem.BookStatus = LiberatedStatus.Liberated;
		WishlistBookSaver.CurrentLibraryBookLookup = _ => owned;

		Assert.IsFalse(WishlistBookSaver.ShouldSavePreviewNow(stale));
		Assert.IsFalse(WishlistBookSaver.CanSavePreview(owned));
	}

	[TestMethod]
	public void preview_save_is_skipped_when_the_folder_already_holds_a_full_audiobook()
	{
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");
		var directory = WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(directory);
		File.WriteAllBytes(Path.Combine(directory, "The Hobbit.m4b"), [0, 1, 2, 3]);

		Assert.IsTrue(WishlistBookSaver.FolderHasFullAudiobook(directory));
		Assert.IsFalse(WishlistBookSaver.ShouldSavePreviewNow(wish));
	}

	[TestMethod]
	public void sample_audio_is_not_treated_as_a_full_audiobook()
	{
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");
		var directory = WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(directory);
		File.WriteAllBytes(Path.Combine(directory, "The Hobbit.sample.mp3"), [0xFF, 0xFB, 0x90, 0x00]);

		Assert.IsFalse(WishlistBookSaver.FolderHasFullAudiobook(directory));
	}

	[TestMethod]
	public void wishlist_preview_files_tell_a_full_download_to_overwrite_cover_and_metadata()
	{
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var directory = WishlistBookSaver.GetSavedDirectory(book)!;
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, "The Hobbit.metadata.json"), """{"title":"Preview: The Hobbit"}""");
		File.WriteAllBytes(Path.Combine(directory, "The Hobbit.jpg"), [0xFF, 0xD8]);
		File.WriteAllText(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName), book.Book.AudibleProductId);

		Assert.IsTrue(WishlistBookSaver.ShouldOverwriteExistingFiles(directory));
	}

	[TestMethod]
	public void full_download_cleanup_deletes_numbered_preview_metadata_and_leaves_unrelated_files()
	{
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var directory = WishlistBookSaver.GetSavedDirectory(book)!;
		Directory.CreateDirectory(directory);

		var fullMetadata = Path.Combine(directory, "The Hobbit.metadata.json");
		var previewDuplicate = Path.Combine(directory, "The Hobbit (2).metadata.json");
		var unrelated = Path.Combine(directory, "notes.txt");
		var fullBook = Path.Combine(directory, "The Hobbit.m4b");
		File.WriteAllText(fullMetadata, """{"title":"The Hobbit","Title":"The Hobbit"}""");
		File.WriteAllText(previewDuplicate, """{"title":"Preview: The Hobbit","Title":"Preview: The Hobbit"}""");
		File.WriteAllText(unrelated, "keep me");
		File.WriteAllBytes(fullBook, [0, 1, 2, 3]);
		File.WriteAllBytes(Path.Combine(directory, "The Hobbit.sample.mp3"), [0xFF, 0xFB]);
		File.WriteAllText(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName), book.Book.AudibleProductId);

		WishlistBookSaver.CleanupPreviewArtifacts(book, directory);

		Assert.IsTrue(File.Exists(fullMetadata));
		Assert.IsFalse(File.Exists(previewDuplicate));
		Assert.IsTrue(File.Exists(unrelated));
		Assert.AreEqual("keep me", File.ReadAllText(unrelated));
		Assert.IsTrue(File.Exists(fullBook));
		Assert.IsFalse(File.Exists(Path.Combine(directory, "The Hobbit.sample.mp3")));
		Assert.IsFalse(File.Exists(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName)));
		Assert.AreEqual("The Hobbit", JObject.Parse(File.ReadAllText(fullMetadata)).Value<string>("title"));
	}

	[TestMethod]
	public async Task queued_preview_save_skips_a_book_that_became_owned_before_it_started()
	{
		var stale = Book("B0BOTH0001", wishlist: true, title: "To Your Scattered Bodies Go");
		var owned = Book("B0BOTH0001", wishlist: false, title: "To Your Scattered Bodies Go");
		owned.Book.UserDefinedItem.BookStatus = LiberatedStatus.Liberated;
		WishlistBookSaver.CurrentLibraryBookLookup = _ => owned;

		var directory = WishlistBookSaver.GetSavedDirectory(stale)!;
		Directory.CreateDirectory(directory);
		var fullBook = Path.Combine(directory, "To Your Scattered Bodies Go.m4b");
		File.WriteAllBytes(fullBook, [0, 1, 2, 3]);

		var processable = SaveWishlistInfo.Create(Configuration.Instance);
		var status = await processable.ProcessAsync(stale);

		Assert.IsTrue(status.IsSuccess);
		Assert.IsTrue(File.Exists(fullBook));
		Assert.IsFalse(File.Exists(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName)));
		Assert.IsFalse(Directory.EnumerateFiles(directory, "*.sample.*").Any());
		Assert.IsFalse(Directory.EnumerateFiles(directory, "*(2)*").Any());
	}

	[TestMethod]
	public async Task queued_former_plus_save_skips_when_the_title_is_available_again()
	{
		Configuration.Instance.ScanWishlist = true;
		var stale = Book("B0PLUS0001", wishlist: false, plus: true, absent: true);
		var returned = Book("B0PLUS0001", wishlist: false, plus: true, absent: false);
		WishlistBookSaver.CurrentLibraryBookLookup = _ => returned;

		Assert.IsFalse(WishlistBookSaver.ShouldSavePreviewNow(stale));

		var processable = SaveWishlistInfo.Create(Configuration.Instance);
		var status = await processable.ProcessAsync(stale);

		Assert.IsTrue(status.IsSuccess);
		var directory = WishlistBookSaver.GetSavedDirectory(stale);
		Assert.IsTrue(directory is null || !Directory.Exists(directory) || !File.Exists(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName)));
	}

	[TestMethod]
	public void previews_are_saved_in_a_wishlist_folder_next_to_books()
	{
		var previewRoot = Path.Combine(tempLibationFiles, "Wishlist");
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");

		var previewDirectory = WishlistBookSaver.GetSavedDirectory(wish)!;
		var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(wish, Configuration.Instance);

		Assert.AreNotEqual(Normalize(booksDirectory), Normalize(previewDirectory));
		StringAssert.StartsWith(Normalize(previewDirectory), Normalize(previewRoot));
		Assert.IsTrue(Directory.Exists(previewRoot));
		Assert.AreEqual(
			Path.GetRelativePath(Normalize(booksDir), Normalize(booksDirectory)),
			Path.GetRelativePath(Normalize(previewRoot), Normalize(previewDirectory)));
	}

	[TestMethod]
	public void a_drive_root_books_folder_puts_wishlist_inside_books()
	{
		var driveRoot = Path.GetPathRoot(Path.GetFullPath(booksDir))!;
		Assert.AreEqual(Path.Combine(driveRoot, "Wishlist"), AudioFileStorageExt.ResolvePreviewRootPath(driveRoot));

		var nestedBooks = Path.Combine(tempLibationFiles, "Audible", "Audiobooks");
		Assert.AreEqual(
			Path.Combine(tempLibationFiles, "Audible", "Wishlist"),
			AudioFileStorageExt.ResolvePreviewRootPath(nestedBooks));
	}

	[TestMethod]
	public void saved_state_uses_the_wishlist_folder_beside_books()
	{
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");
		var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(wish, Configuration.Instance);
		Directory.CreateDirectory(booksDirectory);
		File.WriteAllText(Path.Combine(booksDirectory, WishlistBookSaver.SavedMarkerFileName), wish.Book.AudibleProductId);

		Assert.IsFalse(WishlistBookSaver.IsSaved(wish));

		var previewDirectory = WishlistBookSaver.GetSavedDirectory(wish)!;
		Directory.CreateDirectory(previewDirectory);
		File.WriteAllText(Path.Combine(previewDirectory, WishlistBookSaver.SavedMarkerFileName), wish.Book.AudibleProductId);

		Assert.IsTrue(WishlistBookSaver.IsSaved(wish));
	}

	[TestMethod]
	public void an_unavailable_wishlist_folder_fails_instead_of_falling_back_to_books()
	{
		var blocked = Path.Combine(tempLibationFiles, "Wishlist");
		File.WriteAllText(blocked, "blocked");
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");

		var ex = Assert.ThrowsExactly<InvalidOperationException>(() => WishlistBookSaver.EnsurePreviewFolderAvailable());
		StringAssert.Contains(ex.Message, "Wishlist folder is not available");
		Assert.IsNull(WishlistBookSaver.GetSavedDirectory(wish));
		Assert.IsFalse(Directory.EnumerateFileSystemEntries(booksDir).Any());
	}

	[TestMethod]
	public async Task saving_fails_clearly_when_the_wishlist_folder_is_unavailable()
	{
		var blocked = Path.Combine(tempLibationFiles, "Wishlist");
		File.WriteAllText(blocked, "blocked");
		var wish = Book("B0WISH0001", wishlist: true, title: "The Hobbit");

		var processable = SaveWishlistInfo.Create(Configuration.Instance);
		var status = await processable.ProcessAsync(wish);

		Assert.IsFalse(status.IsSuccess);
		StringAssert.Contains(string.Join(" ", status.Errors), "Wishlist folder is not available");
		Assert.IsFalse(Directory.EnumerateFileSystemEntries(booksDir).Any());
	}

	[TestMethod]
	public void full_download_removes_only_libation_preview_files_from_the_wishlist_folder()
	{
		var previewRoot = Path.Combine(tempLibationFiles, "Wishlist");
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var previewDirectory = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(book, Configuration.Instance);
		Directory.CreateDirectory(previewDirectory);

		var cover = AudibleFileStorage.Audio.GetCustomDirFilename(book, previewDirectory, ".jpg", returnFirstExisting: true);
		var metadata = AudibleFileStorage.Audio.GetCustomDirFilename(book, previewDirectory, ".metadata.json", returnFirstExisting: true);
		var sample = Path.Combine(previewDirectory, "The Hobbit.sample.mp3");
		var marker = Path.Combine(previewDirectory, WishlistBookSaver.SavedMarkerFileName);
		var unrelated = Path.Combine(previewDirectory, "notes.txt");
		var sibling = Path.Combine(previewRoot, "other-book");
		Directory.CreateDirectory(sibling);
		File.WriteAllText(Path.Combine(sibling, "keep.txt"), "sibling");
		File.WriteAllBytes(cover, [0xFF, 0xD8]);
		File.WriteAllText(metadata, """{"title":"Preview: The Hobbit"}""");
		File.WriteAllBytes(sample, [0xFF, 0xFB]);
		File.WriteAllText(marker, book.Book.AudibleProductId);
		File.WriteAllText(unrelated, "keep me");

		WishlistBookSaver.RemoveSeparatePreviewFiles(book);

		Assert.IsFalse(File.Exists(cover));
		Assert.IsFalse(File.Exists(metadata));
		Assert.IsFalse(File.Exists(sample));
		Assert.IsFalse(File.Exists(marker));
		Assert.IsTrue(File.Exists(unrelated));
		Assert.AreEqual("keep me", File.ReadAllText(unrelated));
		Assert.IsTrue(Directory.Exists(previewDirectory));
		Assert.IsTrue(File.Exists(Path.Combine(sibling, "keep.txt")));
		Assert.IsTrue(Directory.Exists(previewRoot));
	}

	[TestMethod]
	public void full_download_removes_empty_preview_folders_but_not_the_preview_root()
	{
		var previewRoot = Path.Combine(tempLibationFiles, "Wishlist");
		Configuration.Instance.FolderTemplate = "<author>/<title> [<id>]";
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var previewDirectory = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(book, Configuration.Instance);
		Directory.CreateDirectory(previewDirectory);
		File.WriteAllText(Path.Combine(previewDirectory, WishlistBookSaver.SavedMarkerFileName), book.Book.AudibleProductId);
		File.WriteAllBytes(AudibleFileStorage.Audio.GetCustomDirFilename(book, previewDirectory, ".jpg", returnFirstExisting: true), [0xFF, 0xD8]);

		WishlistBookSaver.RemoveSeparatePreviewFiles(book);

		Assert.IsFalse(Directory.Exists(previewDirectory));
		Assert.IsTrue(Directory.Exists(previewRoot));
		Assert.IsFalse(Directory.EnumerateDirectories(previewRoot).Any());
	}

	[TestMethod]
	public void wishlist_folder_template_sends_previews_under_books_wishlist_and_leaves_full_downloads_unchanged()
	{
		Configuration.Instance.FolderTemplate = JefferyFolderTemplate;
		var book = Book("B002V8DJLG", wishlist: true, title: "To Your Scattered Bodies Go", author: "Philip Jose Farmer");

		var previewDirectory = WishlistBookSaver.GetSavedDirectory(book)!;
		var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(book, Configuration.Instance);

		StringAssert.StartsWith(Normalize(previewDirectory), Normalize(Path.Combine(booksDir, "Wishlist", "Philip Jose Farmer")));
		StringAssert.StartsWith(Normalize(booksDirectory), Normalize(Path.Combine(booksDir, "Audiobooks", "Philip Jose Farmer")));
		Assert.IsFalse(previewDirectory.Contains($"{Path.DirectorySeparatorChar}Audiobooks{Path.DirectorySeparatorChar}"));
		Assert.IsTrue(AudioFileStorageExt.FolderTemplateUsesWishlistCondition());
	}

	[TestMethod]
	public void unavailable_plus_preview_paths_use_the_wishlist_condition_even_when_the_book_is_not_on_the_wishlist()
	{
		Configuration.Instance.ScanWishlist = true;
		Configuration.Instance.FolderTemplate = JefferyFolderTemplate;
		var formerPlus = Book("B0PLUS0001", wishlist: false, plus: true, absent: true, title: "The Hobbit", author: "J. R. R. Tolkien");

		var previewDirectory = WishlistBookSaver.GetSavedDirectory(formerPlus)!;
		var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(formerPlus, Configuration.Instance);

		Assert.IsFalse(formerPlus.IsWishList);
		StringAssert.StartsWith(Normalize(previewDirectory), Normalize(Path.Combine(booksDir, "Wishlist", "J. R. R. Tolkien")));
		StringAssert.StartsWith(Normalize(booksDirectory), Normalize(Path.Combine(booksDir, "Audiobooks", "J. R. R. Tolkien")));
	}

	[TestMethod]
	public void cleanup_after_a_full_download_still_finds_the_preview_folder_when_the_book_is_no_longer_wishlist()
	{
		Configuration.Instance.FolderTemplate = JefferyFolderTemplate;
		var owned = Book("B002V8DJLG", wishlist: false, title: "To Your Scattered Bodies Go", author: "Philip Jose Farmer");
		var previewDirectory = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(owned, Configuration.Instance);
		Directory.CreateDirectory(previewDirectory);
		var marker = Path.Combine(previewDirectory, WishlistBookSaver.SavedMarkerFileName);
		var sample = Path.Combine(previewDirectory, "preview.sample.mp3");
		File.WriteAllText(marker, owned.Book.AudibleProductId);
		File.WriteAllBytes(sample, [0xFF, 0xFB]);

		WishlistBookSaver.RemoveSeparatePreviewFiles(owned);

		Assert.IsFalse(File.Exists(marker));
		Assert.IsFalse(File.Exists(sample));
	}

	[TestMethod]
	public void cleanup_does_not_remove_full_book_files_when_the_template_resolves_both_paths_to_the_same_folder()
	{
		Configuration.Instance.FolderTemplate = "<if wishlist-><title short> [<id>]<-if wishlist><!if wishlist-><title short> [<id>]<-if wishlist>";
		var book = Book("B0BOTH0001", wishlist: false, title: "The Hobbit");
		var previewDirectory = AudibleFileStorage.Audio.GetPreviewDestinationDirectory(book, Configuration.Instance);
		var booksDirectory = AudibleFileStorage.Audio.GetDestinationDirectory(book, Configuration.Instance);
		Assert.AreEqual(Normalize(booksDirectory), Normalize(previewDirectory));

		Directory.CreateDirectory(previewDirectory);
		var fullBook = Path.Combine(previewDirectory, "The Hobbit.m4b");
		var cover = Path.Combine(previewDirectory, "The Hobbit.jpg");
		var metadata = Path.Combine(previewDirectory, "The Hobbit.metadata.json");
		var sample = Path.Combine(previewDirectory, "The Hobbit.sample.mp3");
		var marker = Path.Combine(previewDirectory, WishlistBookSaver.SavedMarkerFileName);
		File.WriteAllBytes(fullBook, [0, 1, 2, 3]);
		File.WriteAllBytes(cover, [0xFF, 0xD8]);
		File.WriteAllText(metadata, """{"title":"The Hobbit"}""");
		File.WriteAllBytes(sample, [0xFF, 0xFB]);
		File.WriteAllText(marker, book.Book.AudibleProductId);

		WishlistBookSaver.RemoveSeparatePreviewFiles(book);

		Assert.IsTrue(File.Exists(fullBook));
		Assert.IsTrue(File.Exists(cover));
		Assert.IsTrue(File.Exists(metadata));
		Assert.IsFalse(File.Exists(sample));
		Assert.IsFalse(File.Exists(marker));
		Assert.IsTrue(Directory.Exists(previewDirectory));
	}

	[TestMethod]
	public void former_plus_preview_save_does_not_treat_the_title_as_wishlist()
	{
		Configuration.Instance.ScanWishlist = true;
		var formerPlus = Book("B0PLUS0001", wishlist: false, plus: true, absent: true);

		Assert.IsTrue(WishlistBookSaver.CanSavePreview(formerPlus));
		Assert.IsFalse(formerPlus.IsWishList);
		Assert.IsFalse(formerPlus.Downloadable);
	}

	// Template paths come back as LongPath, which on Windows includes the \\?\ prefix.
	// Compare through LongPath so Path.Combine expectations match that form.
	private static string Normalize(string path) => ((LongPath)path).Path;

	private const string JefferyFolderTemplate =
		"<if wishlist->Wishlist/<first author>/<if series-><first series>/<has series#-><series#[2]> - <-has><-if series><title short> (<year>) [<id>]<-if wishlist>" +
		"<!if wishlist-><if podcast->Podcasts/<title short> [<id>]<-if podcast><!if podcast->Audiobooks/<first author>/<if series-><first series>/<has series#-><series#[2]> - <-has><-if series><title short> (<year>) [<id>]<-if podcast><-if wishlist>";

	private static LibraryBook Book(string asin, bool wishlist, string? title = null, bool plus = false, bool absent = false, LiberatedStatus status = LiberatedStatus.NotLiberated, string? author = null)
	{
		var contributor = author is null ? Contributor.GetEmpty() : new Contributor(author);
		var book = new Book(new AudibleProductId(asin), title ?? asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		book.UserDefinedItem.BookStatus = status;
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account")
		{
			IsWishList = wishlist,
			AbsentFromLastScan = absent,
			IsAudiblePlus = plus
		};
	}
}
