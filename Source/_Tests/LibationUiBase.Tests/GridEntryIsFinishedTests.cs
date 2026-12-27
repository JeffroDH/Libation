using DataLayer;
using LibationUiBase.GridView;

namespace LibationUiBase.Tests;

[TestClass]
public class GridEntryIsFinishedTests
{
	[TestInitialize]
	public void SetSynchronizationContext()
		=> SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

	private static LibraryBook libraryBook(string asin)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(
			new AudibleProductId(asin),
			asin,
			null,
			null,
			1,
			ContentType.Product,
			[contributor],
			[contributor],
			"us");

		return new LibraryBook(book, new DateTime(2026, 8, 10), "account");
	}

	[TestMethod]
	public void grid_entry_exposes_is_finished_for_display_and_sorting()
	{
		var lb = libraryBook("BOOK");
		lb.Book.UserDefinedItem.IsFinished = true;
		var entry = new LibraryBookEntry(lb);

		Assert.IsTrue(entry.IsFinished);
		Assert.AreEqual(true, entry.GetMemberValue(nameof(GridEntry.IsFinished)));
	}

	[TestMethod]
	public void update_library_book_refreshes_is_finished()
	{
		var lb = libraryBook("BOOK");
		var entry = new LibraryBookEntry(lb);
		Assert.IsFalse(entry.IsFinished);

		lb.Book.UserDefinedItem.IsFinished = true;
		entry.UpdateLibraryBook(lb);

		Assert.IsTrue(entry.IsFinished);
		Assert.AreEqual(true, entry.GetMemberValue(nameof(GridEntry.IsFinished)));
	}
}
