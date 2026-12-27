using DataLayer;
using FileLiberator;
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

	private static LibraryBook Book(string asin, bool wishlist, string? title = null)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), title ?? asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account") { IsWishList = wishlist };
	}
}
