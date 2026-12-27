using DataLayer;
using LibationSearchEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace SearchEngineTests;

[TestClass]
public class WishlistSearchTests
{
	private string indexDirectory = null!;

	[TestInitialize]
	public void Initialize()
	{
		indexDirectory = Path.Combine(Path.GetTempPath(), "LibationSearchEngineTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(indexDirectory);
	}

	[TestCleanup]
	public void Cleanup()
	{
		try
		{
			if (Directory.Exists(indexDirectory))
				Directory.Delete(indexDirectory, recursive: true);
		}
		catch (IOException)
		{
		}
	}

	[TestMethod]
	public void IsWishList_can_be_filtered_and_negated()
	{
		var owned = Book("B0OWNED001", wishlist: false);
		var wish = Book("B0WISH0001", wishlist: true);
		var engine = new SearchEngine(indexDirectory);
		engine.CreateNewIndex([owned, wish]);

		CollectionAssert.AreEqual(new[] { "B0WISH0001" }, Search(engine, "IsWishList:true"));
		CollectionAssert.AreEqual(new[] { "B0WISH0001" }, Search(engine, "Wishlist"));
		CollectionAssert.AreEqual(new[] { "B0OWNED001" }, Search(engine, "-IsWishList"));
	}

	private static string[] Search(SearchEngine engine, string query)
		=> [.. engine.Search(query).Docs.Select(d => d.ProductId).Order()];

	private static LibraryBook Book(string asin, bool wishlist)
	{
		var contributor = Contributor.GetEmpty();
		var book = new Book(new AudibleProductId(asin), $"Title {asin}", null, null, 1, ContentType.Product, [contributor], [contributor], "us");
		return new LibraryBook(book, new DateTime(2026, 8, 15), "account") { IsWishList = wishlist };
	}
}
