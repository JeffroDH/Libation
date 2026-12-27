using DataLayer;
using LibationUiBase.GridView;

namespace LibationUiBase.Tests;

/// <summary>
/// The upload entry is offered for any selection with a downloaded book, whether or not Audiobookshelf
/// is configured: an unconfigured click explains what is missing instead of hiding the feature.
/// </summary>
[TestClass]
public class GridContextMenuUploadTests
{
	[TestInitialize]
	public void SetSynchronizationContext()
		=> SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

	private static LibraryBookEntry Entry(LiberatedStatus status, string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), asin, null, null, 1, ContentType.Product, [contributor], [contributor], "us");
		book.UserDefinedItem.BookStatus = status;
		return new LibraryBookEntry(new LibraryBook(book, new DateTime(2026, 8, 10), "account"));
	}

	[TestMethod]
	public void upload_menu_is_enabled_for_a_downloaded_book()
	{
		var ctx = new GridContextMenu([Entry(LiberatedStatus.Liberated, "B0LIB00001")], '&');

		Assert.IsTrue(ctx.UploadToAudiobookshelfEnabled);
		Assert.AreEqual("&Upload to Audiobookshelf", ctx.UploadToAudiobookshelfText);
	}

	[TestMethod]
	public void upload_menu_is_disabled_when_no_selected_book_is_downloaded()
	{
		var ctx = new GridContextMenu(
			[Entry(LiberatedStatus.NotLiberated, "B0NOTLIB01"), Entry(LiberatedStatus.Error, "B0ERROR001")],
			'&');

		Assert.IsFalse(ctx.UploadToAudiobookshelfEnabled);
	}

	[TestMethod]
	public void upload_menu_is_enabled_when_any_selected_book_is_downloaded()
	{
		var ctx = new GridContextMenu(
			[Entry(LiberatedStatus.NotLiberated, "B0NOTLIB01"), Entry(LiberatedStatus.Liberated, "B0LIB00002")],
			'&');

		Assert.IsTrue(ctx.UploadToAudiobookshelfEnabled);
	}
}