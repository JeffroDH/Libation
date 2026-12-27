using DataLayer;
using LibationSearchEngine;
using LibationUiBase.GridView;
using Lucene.Net.Documents;

namespace LibationUiBase.Tests;

[TestClass]
public class GridQueryExtensionsTests
{
	[TestInitialize]
	public void SetSynchronizationContext()
		=> SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());

	private static LibraryBook libraryBook(string asin, ContentType contentType, string? seriesAsin = null)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(
			new AudibleProductId(asin),
			asin,
			null,
			null,
			1,
			contentType,
			[contributor],
			[contributor],
			"us");

		if (seriesAsin is not null)
			book.UpsertSeries(new Series(new AudibleSeriesId(seriesAsin), $"Series {seriesAsin}"), "1");

		return new LibraryBook(book, new DateTime(2026, 8, 10), "account");
	}

	private static LibraryBookEntry bookEntry(string asin)
		=> new(libraryBook(asin, ContentType.Product));

	private static SearchResultSet searchResult(params string[] asins)
		=> new("test", asins.Select(asin =>
		{
			var doc = new Document();
			doc.Add(new Field(SearchEngine._ID_, asin, Field.Store.YES, Field.Index.NOT_ANALYZED));
			return new ScoreDocExplicit(doc, 1f);
		}));

	[TestMethod]
	public void search_sets_differ_handles_nulls_and_subset_direction()
	{
		GridEntry a = bookEntry("A");
		GridEntry b = bookEntry("B");
		HashSet<GridEntry>? nullSet = null;
		var setA = new HashSet<GridEntry> { a };
		var setAB = new HashSet<GridEntry> { a, b };
		var otherSetA = new HashSet<GridEntry> { a };
		var setB = new HashSet<GridEntry> { b };

		Assert.IsFalse(nullSet.SearchSetsDiffer(null));
		Assert.IsTrue(nullSet.SearchSetsDiffer(setA));
		Assert.IsTrue(setA.SearchSetsDiffer(null));
		Assert.IsFalse(setA.SearchSetsDiffer(otherSetA));
		Assert.IsFalse(setA.SearchSetsDiffer(setAB));
		Assert.IsTrue(setAB.SearchSetsDiffer(setA));
		Assert.IsTrue(setA.SearchSetsDiffer(setB));
	}

	[TestMethod]
	public void filter_entries_returns_null_without_search_result_set()
	{
		GridEntry[] entries = [bookEntry("A")];

		Assert.IsNull(entries.FilterEntries(null));
	}

	[TestMethod]
	public void filter_entries_returns_only_matching_books()
	{
		GridEntry a = bookEntry("A");
		GridEntry b = bookEntry("B");
		GridEntry[] entries = [a, b];

		var filtered = entries.FilterEntries(searchResult("A"));

		CollectionAssert.AreEquivalent(new[] { a }, filtered!.ToList());
		Assert.IsEmpty(entries.FilterEntries(searchResult()));
	}

	[TestMethod]
	public void filter_entries_adds_series_parent_of_a_matching_episode()
	{
		var parent = libraryBook("SHOW", ContentType.Parent, "SHOW");
		var childBook = libraryBook("EPISODE", ContentType.Episode, "SHOW");
		var series = new SeriesEntry(parent, childBook);
		var child = series.Children.Single();
		GridEntry outside = bookEntry("OUTSIDE");
		GridEntry[] entries = [outside, child, series];

		var filtered = entries.FilterEntries(searchResult("EPISODE"));

		CollectionAssert.AreEquivalent(new GridEntry[] { child, series }, filtered!.ToList());
	}
}