using DataLayer;
using FileLiberator;
using LibationFileManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;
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

	private static LibraryBook Book(string asin, bool wishlist)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account") { IsWishList = wishlist };
	}
}
