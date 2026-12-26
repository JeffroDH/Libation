using AudibleUtilities;
using DataLayer;
using DtoImporterService;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudibleCategoryLadder = AudibleApi.Common.CategoryLadder;
using Item = AudibleApi.Common.Item;
using Ladder = AudibleApi.Common.Ladder;

namespace ApplicationServices.Tests;

/// <summary>
/// A category ladder's order comes from the persisted position of each category in the ladder,
/// not from the order in which the database happens to return the join rows (issue #2212).
/// </summary>
[TestClass]
public class CategoryLadderOrderTests
{
	private const string Asin = "B0LADDER01";
	private const string OtherAsin = "B0LADDER02";
	private const string MigrationBeforeLadderPositions = "20260826123725_AddBookCopyright";

	private string dbPath = null!;

	[TestInitialize]
	public void CreateDatabasePath()
	{
		dbPath = Path.Combine(Path.GetTempPath(), $"CategoryLadderOrderTests-{Guid.NewGuid():N}.db");
	}

	[TestCleanup]
	public void DeleteDatabase() => File.Delete(dbPath);

	private LibationContext OpenDatabase() => LibationContextFactory.CreateSqlite($"Data Source={dbPath};Pooling=False");

	private static Category Category(string id, string name) => new(new AudibleCategoryId(id), name);

	private static Item ItemWithLadders(string asin, params (string Id, string Name)[][] ladders)
		=> new()
		{
			Asin = asin,
			Title = "Title",
			ContentType = "Product",
			CategoryLadders =
			[
				.. ladders.Select(ladder => new AudibleCategoryLadder
				{
					Ladder = [.. ladder.Select(category => new Ladder { Id = category.Id, Name = category.Name })]
				})
			]
		};

	private void Import(params Item[] items)
	{
		using var context = OpenDatabase();
		LibationContextFactory.ApplyMigrations(context, dbPath);
		new LibraryBookImporter(context, new HashSet<string>()).Import([.. items.Select(item => new ImportItem(item, "me@example.com", "us"))]);
		context.SaveChanges();
	}

	private void SaveBookWithLadder(params (string Id, string Name)[] categories)
	{
		using var context = OpenDatabase();
		LibationContextFactory.ApplyMigrations(context, dbPath);

		var ladder = new CategoryLadder(categories.Select(c => Category(c.Id, c.Name)).ToList());
		var book = new Book(
			new AudibleProductId(Asin), "Title", "", "", 600, ContentType.Product,
			[new Contributor("Author")], [new Contributor("Narrator")], "us");
		book.SetCategoryLadders([ladder]);
		context.LibraryBooks.Add(new LibraryBook(book, DateTime.UtcNow, "account"));
		context.SaveChanges();
	}

	[TestMethod]
	public async Task physical_row_order_does_not_change_the_lowest_category()
	{
		SaveBookWithLadder(("cat1", "Business & Careers"), ("cat2", "Money & Finance"), ("cat3", "White Collar & Corporate Crime"));

		// Rewrite the join rows in reverse physical order (what a PostgreSQL table can return after
		// updates or VACUUM FULL) while keeping each category's Position.
		using (var context = OpenDatabase())
		{
			var ids = new Dictionary<string, int>();
			foreach (var audibleId in new[] { "cat1", "cat2", "cat3" })
				ids[audibleId] = await context.Database
					.SqlQueryRaw<int>("""SELECT "CategoryId" AS "Value" FROM "Categories" WHERE "AudibleCategoryId" = {0}""", audibleId)
					.SingleAsync();
			var ladderId = await context.Database
				.SqlQueryRaw<int>("SELECT \"CategoryLadderId\" AS \"Value\" FROM \"CategoryLadders\"")
				.SingleAsync();

			await context.Database.ExecuteSqlRawAsync("""DELETE FROM "CategoryCategoryLadder" """);
			await context.Database.ExecuteSqlAsync(
				$"""INSERT INTO "CategoryCategoryLadder" ("_categoriesCategoryId", "_categoryLaddersCategoryLadderId", "Position") VALUES ({ids["cat3"]}, {ladderId}, 2), ({ids["cat2"]}, {ladderId}, 1), ({ids["cat1"]}, {ladderId}, 0)""");
		}

		using (var context = OpenDatabase())
		{
			var book = context.GetLibraryBook_Flat_NoTracking(Asin)!.Book;
			var ladder = book.Categories.Single().CategoryLadder;

			CollectionAssert.AreEqual(
				new[] { "Business & Careers", "Money & Finance", "White Collar & Corporate Crime" },
				ladder.Categories.Select(c => c.Name).ToArray());
			CollectionAssert.AreEqual(new[] { "White Collar & Corporate Crime" }, book.LowestCategoryNames());
		}
	}

	[TestMethod]
	public void a_category_repeated_in_a_ladder_is_imported_once()
	{
		Import(ItemWithLadders(Asin,
			[("cat1", "Business & Careers"), ("cat2", "Money & Finance"), ("cat1", "Business & Careers")],
			[("cat3", "Zeta"), ("cat3", "Zeta")]));

		using var context = OpenDatabase();
		var book = context.GetLibraryBook_Flat_NoTracking(Asin)!.Book;
		var ladders = book.Categories.Select(c => c.CategoryLadder).OrderBy(l => l.CategoryLadderId).ToList();

		Assert.AreEqual(2, ladders.Count);
		Assert.AreEqual("Business & Careers > Money & Finance", ladders[0].ToString());
		CollectionAssert.AreEqual(new[] { 0, 1 }, ladders[0].CategoriesLink.Select(link => link.Position).Order().ToArray());
		Assert.AreEqual("Zeta", ladders[1].ToString());
		CollectionAssert.AreEqual(new[] { 0 }, ladders[1].CategoriesLink.Select(link => link.Position).ToArray());
	}

	[TestMethod]
	public void rescans_keep_ladders_whose_category_ids_are_out_of_audible_order()
	{
		// Fiction and Mystery are stored first. Classics is stored in the same import, so its CategoryId is larger
		// than Fiction's and EF inserts that ladder's join rows in category-id order, not in audible order.
		var firstItem = ItemWithLadders(Asin, [("cat1", "Fiction"), ("cat2", "Mystery")]);
		var secondItem = ItemWithLadders(OtherAsin, [("cat3", "Classics"), ("cat1", "Fiction")]);
		Import(firstItem, secondItem);

		using (var context = OpenDatabase())
		{
			var book = context.GetLibraryBook_Flat_NoTracking(OtherAsin)!.Book;
			var ladder = book.Categories.Single().CategoryLadder;

			Assert.AreEqual("Classics > Fiction", ladder.ToString());
			CollectionAssert.AreEqual(new[] { "Fiction" }, book.LowestCategoryNames());
		}

		// Rescanning must find the stored ladders in audible order: no duplicate ladder and no reordering.
		Import(firstItem, secondItem);

		using (var context = OpenDatabase())
		{
			var ladders = context.GetCategoryLadders().OrderBy(l => l.CategoryLadderId).ToList();
			Assert.AreEqual(2, ladders.Count);
			Assert.AreEqual("Fiction > Mystery", ladders[0].ToString());
			Assert.AreEqual("Classics > Fiction", ladders[1].ToString());
			Assert.AreEqual("Classics > Fiction", context.GetLibraryBook_Flat_NoTracking(OtherAsin)!.Book.Categories.Single().CategoryLadder.ToString());
		}
	}

	[TestMethod]
	public void ladders_with_the_same_categories_in_another_order_are_kept_apart()
	{
		var item = ItemWithLadders(Asin,
			[("cat1", "Fiction"), ("cat2", "Horror")],
			[("cat2", "Horror"), ("cat1", "Fiction")]);
		Import(item);

		using (var context = OpenDatabase())
		{
			var ladders = context.GetLibraryBook_Flat_NoTracking(Asin)!.Book.Categories.Select(c => c.CategoryLadder.ToString()).Order().ToArray();
			CollectionAssert.AreEqual(new[] { "Fiction > Horror", "Horror > Fiction" }, ladders);
		}

		// Rescanning must match each ladder by its own order and must not add duplicates.
		Import(item);

		using (var context = OpenDatabase())
		{
			Assert.AreEqual(2, context.GetCategoryLadders().Count());
			var ladders = context.GetLibraryBook_Flat_NoTracking(Asin)!.Book.Categories.Select(c => c.CategoryLadder.ToString()).Order().ToArray();
			CollectionAssert.AreEqual(new[] { "Fiction > Horror", "Horror > Fiction" }, ladders);
		}
	}

	[TestMethod]
	public async Task migration_assigns_positions_in_existing_row_order_and_removes_orphan_ladders()
	{
		using (var context = OpenDatabase())
		{
			await context.GetService<IMigrator>().MigrateAsync(MigrationBeforeLadderPositions);

			await context.Database.ExecuteSqlRawAsync(
				"""
				INSERT INTO "Categories" ("CategoryId", "AudibleCategoryId", "Name") VALUES
					(1, 'cat1', 'Business & Careers'),
					(2, 'cat2', 'Money & Finance'),
					(3, 'cat3', 'White Collar & Corporate Crime'),
					(4, 'cat4', 'Fiction'),
					(5, 'cat5', 'Horror');
				INSERT INTO "CategoryLadders" ("CategoryLadderId") VALUES (10), (20), (30);
				-- Row insertion order is the order the old implicit join table returned on SQLite.
				INSERT INTO "CategoryCategoryLadder" ("_categoriesCategoryId", "_categoryLaddersCategoryLadderId") VALUES
					(1, 10), (2, 10), (3, 10),
					(4, 20), (5, 20),
					(4, 30);
				INSERT INTO "Books" ("BookId", "AudibleProductId", "ContentType", "Description", "IsAbridged", "IsSpatial", "LengthInMinutes", "Locale", "Subtitle", "Title", "Rating_OverallRating", "Rating_PerformanceRating", "Rating_StoryRating")
					VALUES (100, 'B0LADDER01', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0);
				-- Ladder 10 is used; ladders 20 and 30 are orphans.
				INSERT INTO "BookCategory" ("BookId", "CategoryLadderId") VALUES (100, 10);
				""");
		}

		using (var context = OpenDatabase())
		{
			LibationContextFactory.ApplyMigrations(context, dbPath);

			var ladders = context.GetCategoryLadders().OrderBy(l => l.CategoryLadderId).ToList();
			Assert.AreEqual(1, ladders.Count);
			Assert.AreEqual(10, ladders[0].CategoryLadderId);
			CollectionAssert.AreEqual(
				new[] { "Business & Careers", "Money & Finance", "White Collar & Corporate Crime" },
				ladders[0].Categories.Select(c => c.Name).ToArray());
			CollectionAssert.AreEqual(new[] { 0, 1, 2 }, ladders[0].CategoriesLink.Select(link => link.Position).Order().ToArray());

			Assert.AreEqual(0, await context.Database
				.SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM "CategoryCategoryLadder" WHERE "_categoryLaddersCategoryLadderId" IN (20, 30)""")
				.SingleAsync());
			Assert.AreEqual(1, await context.Database
				.SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM "BookCategory" WHERE "CategoryLadderId" = 10""")
				.SingleAsync());

			// cat4 and cat5 were only used by the deleted orphan ladders, so their category rows are removed too.
			CollectionAssert.AreEqual(new[] { "cat1", "cat2", "cat3" }, await ReadCategoryIds());
		}
	}

	[TestMethod]
	public async Task migration_merges_only_duplicate_ladders_that_show_the_same_order()
	{
		using (var context = OpenDatabase())
		{
			await context.GetService<IMigrator>().MigrateAsync(MigrationBeforeLadderPositions);

			await context.Database.ExecuteSqlRawAsync(
				"""
				INSERT INTO "Categories" ("CategoryId", "AudibleCategoryId", "Name") VALUES
					(1, 'cat1', 'Fiction'),
					(2, 'cat2', 'Horror');
				INSERT INTO "CategoryLadders" ("CategoryLadderId") VALUES (10), (20), (30), (40);
				-- 10, 20 and 40 have the same stored order [Fiction, Horror]; 30 is stored the other way round.
				INSERT INTO "CategoryCategoryLadder" ("_categoriesCategoryId", "_categoryLaddersCategoryLadderId") VALUES
					(1, 10), (2, 10),
					(1, 20), (2, 20),
					(2, 30), (1, 30),
					(1, 40), (2, 40);
				INSERT INTO "Books" ("BookId", "AudibleProductId", "ContentType", "Description", "IsAbridged", "IsSpatial", "LengthInMinutes", "Locale", "Subtitle", "Title", "Rating_OverallRating", "Rating_PerformanceRating", "Rating_StoryRating")
					VALUES (100, 'B0LADDER01', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0),
					       (101, 'B0LADDER02', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0),
					       (102, 'B0LADDER03', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0);
				INSERT INTO "BookCategory" ("BookId", "CategoryLadderId") VALUES
					(100, 10), (100, 20),
					(101, 20),
					(102, 30);
				""");
		}

		using (var context = OpenDatabase())
		{
			LibationContextFactory.ApplyMigrations(context, dbPath);

			var ladders = context.GetCategoryLadders().OrderBy(l => l.CategoryLadderId).ToList();
			CollectionAssert.AreEqual(new[] { 10, 30 }, ladders.Select(l => l.CategoryLadderId).ToArray());
			Assert.AreEqual("Fiction > Horror", ladders[0].ToString());
			Assert.AreEqual("Horror > Fiction", ladders[1].ToString());

			var bookCategories = await context.Database
				.SqlQueryRaw<string>("""SELECT "BookId" || ':' || "CategoryLadderId" AS "Value" FROM "BookCategory" ORDER BY "BookId", "CategoryLadderId" """)
				.ToListAsync();
			CollectionAssert.AreEqual(new[] { "100:10", "101:10", "102:30" }, bookCategories);
			Assert.AreEqual(0, await context.Database
				.SqlQueryRaw<int>("""SELECT COUNT(*) AS "Value" FROM "CategoryCategoryLadder" WHERE "_categoryLaddersCategoryLadderId" NOT IN (10, 30)""")
				.SingleAsync());
		}
	}

	[TestMethod]
	public async Task rescanning_a_migrated_library_saves_the_audible_order()
	{
		using (var context = OpenDatabase())
		{
			await context.GetService<IMigrator>().MigrateAsync(MigrationBeforeLadderPositions);

			await context.Database.ExecuteSqlRawAsync(
				"""
				INSERT INTO "Categories" ("CategoryId", "AudibleCategoryId", "Name") VALUES
					(1, 'cat1', 'Fiction'),
					(2, 'cat2', 'Mystery'),
					(3, 'cat3', 'Classics'),
					(4, 'cat4', 'Fantasy');
				INSERT INTO "CategoryLadders" ("CategoryLadderId") VALUES (10), (20), (30);
				-- The old implicit join table stored ladder 20 in category-id order, the reverse of its audible order.
				-- Ladder 30 is an orphan and cat4 is only used by it.
				INSERT INTO "CategoryCategoryLadder" ("_categoriesCategoryId", "_categoryLaddersCategoryLadderId") VALUES
					(1, 10), (2, 10),
					(1, 20), (3, 20),
					(4, 30);
				INSERT INTO "Books" ("BookId", "AudibleProductId", "ContentType", "Description", "IsAbridged", "IsSpatial", "LengthInMinutes", "Locale", "Subtitle", "Title", "Rating_OverallRating", "Rating_PerformanceRating", "Rating_StoryRating")
					VALUES (100, 'B0LADDER01', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0),
					       (101, 'B0LADDER02', 0, '', 0, 0, 600, 'us', '', 'Title', 0, 0, 0);
				INSERT INTO "UserDefinedItem" ("BookId", "BookStatus", "IsFinished", "Tags", "Rating_OverallRating", "Rating_PerformanceRating", "Rating_StoryRating")
					VALUES (100, 0, 0, '', 0, 0, 0), (101, 0, 0, '', 0, 0, 0);
				INSERT INTO "BookCategory" ("BookId", "CategoryLadderId") VALUES (100, 10), (101, 20);
				""");
		}

		using (var context = OpenDatabase())
		{
			LibationContextFactory.ApplyMigrations(context, dbPath);

			// The migration can only keep the stored order: ladder 20 is backwards until the book is scanned again.
			Assert.AreEqual("Fiction > Classics", context.GetCategoryLadders().Single(l => l.CategoryLadderId == 20).ToString());

			context.LibraryBooks.Add(new LibraryBook(context.Books.Single(b => b.BookId == 100), DateTime.UtcNow, "account"));
			context.LibraryBooks.Add(new LibraryBook(context.Books.Single(b => b.BookId == 101), DateTime.UtcNow, "account"));
			context.SaveChanges();
		}

		// The migration can only keep the stored order: ladder 20 is backwards until the book is scanned again.
		// The scan reuses the Fantasy category that the migration deleted with the orphan ladder, and adds no
		// second row for it: CategoryImporter builds its category cache from the ladders only.
		var firstItem = ItemWithLadders(Asin, [("cat1", "Fiction"), ("cat2", "Mystery")]);
		var secondItem = ItemWithLadders(OtherAsin, [("cat3", "Classics"), ("cat1", "Fiction"), ("cat4", "Fantasy")]);
		Import(firstItem, secondItem);

		CollectionAssert.AreEqual(new[] { "cat1", "cat2", "cat3", "cat4" }, await ReadCategoryIds());

		using (var context = OpenDatabase())
		{
			// The scan saved the audible order as a new ladder and pointed the book at it. The old ladder is unused.
			var ladders = context.GetCategoryLadders().OrderBy(l => l.CategoryLadderId).ToList();
			CollectionAssert.AreEqual(
				new[] { "Fiction > Mystery", "Fiction > Classics", "Classics > Fiction > Fantasy" },
				ladders.Select(l => l.ToString()).ToArray());
			Assert.AreEqual("Classics > Fiction > Fantasy", context.GetLibraryBook_Flat_NoTracking(OtherAsin)!.Book.Categories.Single().CategoryLadder.ToString());
		}

		// Scanning again finds the corrected ladder, adds nothing more and creates no category rows.
		Import(firstItem, secondItem);

		using (var context = OpenDatabase())
		{
			Assert.AreEqual(3, context.GetCategoryLadders().Count());
			CollectionAssert.AreEqual(new[] { "cat1", "cat2", "cat3", "cat4" }, await ReadCategoryIds());
		}
	}

	// Audible ids of every category row, so a category inserted twice shows up as a repeated id.
	private async Task<string[]> ReadCategoryIds()
	{
		using var context = OpenDatabase();
		return [.. await context.Database
			.SqlQueryRaw<string>("""SELECT "AudibleCategoryId" AS "Value" FROM "Categories" ORDER BY "AudibleCategoryId" """)
			.ToListAsync()];
	}
}