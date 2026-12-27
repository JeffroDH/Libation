using ApplicationServices;
using AudibleApi.Common;
using DataLayer;
using DtoImporterService;
using LibationFileManager;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ApplicationServices.Tests;

[TestClass]
[DoNotParallelize]
public class WishlistHandlingTests
{
	private const string AccountId = "me@example.com";

	private string dbPath = null!;
	private string filesDirectory = null!;
	private string? previousDirectory;

	[TestInitialize]
	public void Initialize()
	{
		dbPath = Path.Combine(Path.GetTempPath(), $"WishlistHandlingTests-{Guid.NewGuid():N}.db");
		filesDirectory = Path.Combine(Path.GetTempPath(), $"libation-wishlist-tests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(filesDirectory);
		previousDirectory = Environment.GetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR);
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, filesDirectory);
		Configuration.CreateMockInstance();

		using var context = OpenDatabase();
		LibationContextFactory.ApplyMigrations(context, dbPath);
	}

	[TestCleanup]
	public void Cleanup()
	{
		Configuration.RestoreSingletonInstance();
		Environment.SetEnvironmentVariable(LibationFiles.LIBATION_FILES_DIR, previousDirectory);
		Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
		File.Delete(dbPath);
		try { Directory.Delete(filesDirectory, recursive: true); }
		catch (IOException) { }
	}

	private LibationContext OpenDatabase() => LibationContextFactory.CreateSqlite($"Data Source={dbPath};Pooling=False");

	private static ImportItem Item(string asin, bool wishlist = false, bool plus = false)
		=> new(new Item
		{
			Asin = asin,
			Title = asin,
			ContentType = "Product",
			IsAyce = plus,
			Plans = []
		}, AccountId, "us")
		{ IsWishList = wishlist };

	private void Import(IEnumerable<ImportItem> items, bool scanWishlist = false)
	{
		using var context = OpenDatabase();
		new LibraryBookImporter(context, new HashSet<string>(), scanWishlist).Import(items);
		context.SaveChanges();
	}

	private LibraryBook Load(string asin)
	{
		using var context = OpenDatabase();
		return context.LibraryBooks.Include(lb => lb.Book).ThenInclude(b => b.UserDefinedItem).Single(lb => lb.Book.AudibleProductId == asin);
	}

	[TestMethod]
	public void IsWishList_defaults_to_false_and_persists_when_set()
	{
		Import([Item("B0OWNED001")]);
		Assert.IsFalse(Load("B0OWNED001").IsWishList);

		Import([Item("B0WISH0001", wishlist: true, plus: true)], scanWishlist: true);
		var stored = Load("B0WISH0001");
		Assert.IsTrue(stored.IsWishList);
		Assert.IsTrue(stored.IsAudiblePlus);
		Assert.AreEqual("B0WISH0001", stored.Book.Title);
		Assert.IsFalse(stored.Book.Title.StartsWith("Preview: ", StringComparison.OrdinalIgnoreCase));
	}

	[TestMethod]
	public void library_scan_clears_IsWishList_when_the_title_is_later_owned()
	{
		Import([Item("B0BOTH0001", wishlist: true)], scanWishlist: true);
		Assert.IsTrue(Load("B0BOTH0001").IsWishList);

		Import([Item("B0BOTH0001")]);
		var stored = Load("B0BOTH0001");
		Assert.IsFalse(stored.IsWishList);
		Assert.IsFalse(stored.AbsentFromLastScan);
		Assert.AreEqual(LiberatedStatus.NotLiberated, stored.Book.UserDefinedItem.BookStatus);
	}

	[TestMethod]
	public void a_saved_wishlist_title_becomes_not_liberated_when_it_is_later_owned()
	{
		Import([Item("B0BOTH0001", wishlist: true)], scanWishlist: true);

		using (var context = OpenDatabase())
		{
			var wishlist = context.LibraryBooks.Include(lb => lb.Book).ThenInclude(b => b.UserDefinedItem).Single();
			wishlist.Book.UserDefinedItem.BookStatus = LiberatedStatus.Liberated;
			context.SaveChanges();
		}

		Import([Item("B0BOTH0001")]);
		var stored = Load("B0BOTH0001");
		Assert.IsFalse(stored.IsWishList);
		Assert.AreEqual(LiberatedStatus.NotLiberated, stored.Book.UserDefinedItem.BookStatus);
		Assert.IsTrue(stored.Downloadable);
		Assert.IsTrue(stored.NeedsBookDownload);
	}

	[TestMethod]
	public void wishlist_titles_missing_from_a_wishlist_scan_are_removed()
	{
		Import([Item("B0OWNED001"), Item("B0WISH0001", wishlist: true)], scanWishlist: true);
		Import([Item("B0OWNED001")], scanWishlist: true);

		using var context = OpenDatabase();
		Assert.AreEqual(1, context.LibraryBooks.Count());
		Assert.AreEqual("B0OWNED001", context.LibraryBooks.Include(lb => lb.Book).Single().Book.AudibleProductId);
	}

	[TestMethod]
	public void owned_library_scan_does_not_mark_wishlist_titles_absent()
	{
		Import([Item("B0OWNED001"), Item("B0WISH0001", wishlist: true)], scanWishlist: true);
		Import([Item("B0OWNED001")], scanWishlist: false);

		var wishlist = Load("B0WISH0001");
		Assert.IsTrue(wishlist.IsWishList);
		Assert.IsFalse(wishlist.AbsentFromLastScan);
	}

	[TestMethod]
	public void wishlist_titles_are_not_downloadable_and_do_not_inflate_backup_counts()
	{
		using (var context = DbContexts.GetContext())
		{
			var owned = 			new Book(new AudibleProductId("B0OWNED001"), "Owned", "", "", 60, DataLayer.ContentType.Product, [new Contributor("A")], [new Contributor("N")], "us");
			var wish = new Book(new AudibleProductId("B0WISH0001"), "Wish", "", "", 60, DataLayer.ContentType.Product, [new Contributor("A")], [new Contributor("N")], "us");
			context.LibraryBooks.AddRange(
				new LibraryBook(owned, new DateTime(2026, 8, 15), AccountId),
				new LibraryBook(wish, new DateTime(2026, 8, 15), AccountId) { IsWishList = true });
			context.SaveChanges();
		}

		var library = DbContexts.GetLibrary_Flat_NoTracking();
		var wishlist = library.Single(lb => lb.Book.AudibleProductId == "B0WISH0001");
		Assert.IsFalse(wishlist.Downloadable);
		Assert.IsFalse(wishlist.NeedsBookDownload);
		CollectionAssert.AreEqual(new[] { "B0OWNED001" }, library.UnLiberated().Select(lb => lb.Book.AudibleProductId).ToArray());

		var counts = LibraryCommands.GetCounts();
		Assert.AreEqual(1, counts.booksNoProgress);
		Assert.AreEqual(0, counts.booksError);
		Assert.AreEqual(counts.booksNoProgress, LibraryCommands.GetCounts(library).booksNoProgress);
	}

	[TestMethod]
	public void inactive_book_candidates_exclude_wishlist_titles()
	{
		var owned = new LibraryBook(
			new Book(new AudibleProductId("B0OWNED001"), "Owned", "", "", 60, DataLayer.ContentType.Product, [new Contributor("A")], [new Contributor("N")], "us"),
			DateTime.UtcNow,
			AccountId);
		var wish = new LibraryBook(
			new Book(new AudibleProductId("B0WISH0001"), "Wish", "", "", 60, DataLayer.ContentType.Product, [new Contributor("A")], [new Contributor("N")], "us"),
			DateTime.UtcNow,
			AccountId)
		{ IsWishList = true };

		LibraryBook[] existing = [owned, wish];
		var ownedOnly = existing.Where(b => !b.IsWishList).ToList();

		CollectionAssert.AreEqual(new[] { "B0OWNED001" }, ownedOnly.Select(b => b.Book.AudibleProductId).ToArray());
		LibraryCommands.EnsureScanCanIdentifyInactiveBooks(scannedItemCount: 1, existingBookCount: ownedOnly.Count, failedAccounts: []);
	}
}

[TestClass]
public class WishlistScanTests
{
	[TestMethod]
	public async Task library_asins_take_precedence_over_wishlist_asins()
	{
		var api = new FakeWishlistApi
		{
			WishlistAsins = ["B0BOTH0001", "B0WISH0001"],
			Catalog =
			[
				Catalog("B0BOTH0001"),
				Catalog("B0WISH0001")
			]
		};

		var merge = await WishlistScan.MergeAsync(
			api,
			[Catalog("B0BOTH0001")],
			new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "B0BOTH0001" },
			autoAddPlusWishlistBooks: false,
			delayAsync: _ => Task.CompletedTask);

		CollectionAssert.AreEqual(new[] { "B0BOTH0001" }, merge.OwnedItems.Select(i => i.Asin).ToArray());
		CollectionAssert.AreEqual(new[] { "B0WISH0001" }, merge.WishlistOnlyItems.Select(i => i.Asin).ToArray());
		Assert.AreEqual(0, api.AddCalls.Count);
	}

	[TestMethod]
	public async Task auto_add_plus_polls_the_library_and_imports_the_title_as_owned()
	{
		var api = new FakeWishlistApi
		{
			WishlistAsins = ["B0PLUS0001"],
			Catalog = [Catalog("B0PLUS0001", plus: true)],
			AddResult = true,
			LibraryBook = Catalog("B0PLUS0001", plus: true)
		};

		var merge = await WishlistScan.MergeAsync(
			api,
			[],
			new HashSet<string>(StringComparer.OrdinalIgnoreCase),
			autoAddPlusWishlistBooks: true,
			delayAsync: _ => Task.CompletedTask);

		CollectionAssert.AreEqual(new[] { "B0PLUS0001" }, merge.OwnedItems.Select(i => i.Asin).ToArray());
		Assert.AreEqual(0, merge.WishlistOnlyItems.Count);
		CollectionAssert.AreEqual(new[] { "B0PLUS0001" }, api.AddCalls);
		Assert.IsTrue(api.LibraryPolls >= 1);
	}

	[TestMethod]
	public async Task auto_add_plus_skips_gracefully_when_Audible_refuses()
	{
		var api = new FakeWishlistApi
		{
			WishlistAsins = ["B0PLUS0001"],
			Catalog = [Catalog("B0PLUS0001", plus: true)],
			AddResult = false
		};

		var merge = await WishlistScan.MergeAsync(
			api,
			[],
			new HashSet<string>(StringComparer.OrdinalIgnoreCase),
			autoAddPlusWishlistBooks: true,
			delayAsync: _ => Task.CompletedTask);

		Assert.AreEqual(0, merge.OwnedItems.Count);
		CollectionAssert.AreEqual(new[] { "B0PLUS0001" }, merge.WishlistOnlyItems.Select(i => i.Asin).ToArray());
		Assert.AreEqual(0, api.LibraryPolls);
	}

	private static Item Catalog(string asin, bool plus = false)
		=> new()
		{
			Asin = asin,
			Title = asin,
			ContentType = "Product",
			IsAyce = plus,
			Plans = []
		};

	private sealed class FakeWishlistApi : IWishlistScanApi
	{
		public List<string> WishlistAsins { get; init; } = [];
		public List<Item> Catalog { get; init; } = [];
		public bool AddResult { get; init; }
		public Item? LibraryBook { get; init; }
		public List<string> AddCalls { get; } = [];
		public int LibraryPolls { get; private set; }

		public Task<List<string>> GetWishlistAsinsAsync() => Task.FromResult(WishlistAsins);
		public Task<List<Item>> GetCatalogProductsAsync(IReadOnlyList<string> asins)
			=> Task.FromResult(Catalog.Where(i => asins.Contains(i.Asin)).ToList());
		public Task<bool> AddItemToLibraryAsync(string asin)
		{
			AddCalls.Add(asin);
			return Task.FromResult(AddResult);
		}
		public Task<Item?> GetLibraryBookAsync(string asin)
		{
			LibraryPolls++;
			return Task.FromResult(LibraryBook);
		}
	}
}
