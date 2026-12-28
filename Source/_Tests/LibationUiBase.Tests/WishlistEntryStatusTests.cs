using DataLayer;
using FileLiberator;
using LibationFileManager;
using LibationUiBase.GridView;
using LibationUiBase.StatusIcons;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading;

namespace LibationUiBase.Tests;

[TestClass]
[DoNotParallelize]
public class WishlistEntryStatusTests
{
	private string tempLibationFiles = string.Empty;
	private string booksDir = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
		tempLibationFiles = Path.Combine(Path.GetTempPath(), $"libation-wishlist-icon-tests-{Guid.NewGuid():N}");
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
	public void unsaved_wishlist_tooltip_asks_to_save_metadata()
	{
		var status = new EntryStatus(Book("B0WISH0001"));
		StringAssert.Contains(status.ToolTip, "Click to save metadata");
		Assert.IsFalse(status.ToolTip.Contains("saved"));
	}

	[TestMethod]
	public void saved_wishlist_tooltip_asks_to_open_the_folder()
	{
		var book = Book("B0WISH0001");
		var directory = WishlistBookSaver.GetSavedDirectory(book)!;
		Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, WishlistBookSaver.SavedMarkerFileName), book.Book.AudibleProductId);

		var status = new EntryStatus(book);
		StringAssert.Contains(status.ToolTip, "metadata saved");
		StringAssert.Contains(status.ToolTip, "Click to open folder");
	}

	[TestMethod]
	public void unavailable_former_plus_tooltip_asks_to_save_preview_when_wishlist_scanning_is_on()
	{
		Configuration.Instance.ScanWishlist = true;
		var status = new EntryStatus(FormerPlus("B0PLUS0001"));
		StringAssert.Contains(status.ToolTip, "Unavailable Plus title");
		StringAssert.Contains(status.ToolTip, "Click to save metadata and preview");
	}

	[TestMethod]
	public void unavailable_former_plus_keeps_the_unavailable_message_when_wishlist_scanning_is_off()
	{
		Configuration.Instance.ScanWishlist = false;
		var status = new EntryStatus(FormerPlus("B0PLUS0001"));
		StringAssert.Contains(status.ToolTip, "cannot be downloaded");
	}

	[TestMethod]
	public void saved_and_unsaved_wishlist_icons_are_different()
	{
		var unsaved = StatusImageGenerator.GetPng(LiberateIconDescriptor.ForWishlist(isPlus: false, isSaved: false, isDark: false));
		var saved = StatusImageGenerator.GetPng(LiberateIconDescriptor.ForWishlist(isPlus: false, isSaved: true, isDark: false));
		CollectionAssert.AreNotEqual(unsaved, saved);
	}

	[TestMethod]
	public void wishlist_icon_shows_the_plus_badge_only_when_the_book_is_audible_plus()
	{
		var ordinaryWishlist = new EntryStatus(Book("B0WISH0001"));
		var plusWishlist = Book("B0WISH0002");
		plusWishlist.IsAudiblePlus = true;
		var plusWishlistStatus = new EntryStatus(plusWishlist);
		Configuration.Instance.ScanWishlist = true;
		var formerPlus = new EntryStatus(FormerPlus("B0PLUS0001"));

		Assert.AreEqual(LiberateIconDescriptor.ForWishlist(isPlus: false, isSaved: false, isDark: false), ordinaryWishlist.GetLiberateIconDescriptor());
		Assert.AreEqual(LiberateIconDescriptor.ForWishlist(isPlus: true, isSaved: false, isDark: false), plusWishlistStatus.GetLiberateIconDescriptor());
		Assert.AreEqual(LiberateIconDescriptor.ForWishlist(isPlus: true, isSaved: false, isDark: false), formerPlus.GetLiberateIconDescriptor());
	}

	private static LibraryBook Book(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account") { IsWishList = true };
	}

	private static LibraryBook FormerPlus(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, "", "", 60, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account")
		{
			IsWishList = false,
			IsAudiblePlus = true,
			AbsentFromLastScan = true
		};
	}
}
