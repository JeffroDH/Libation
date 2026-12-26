using DataLayer;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LibationCli.Tests;

[TestClass]
public class CopyDbOptionsTests
{
	[TestMethod]
	[DataRow("Host=db.local;Port=5433;Database=libation;Username=me;Password=s3cr3t")]
	[DataRow("host=db.local;port=5433;database=libation;username=me;PWD=s3cr3t")]
	[DataRow("Host=db.local;Port=5433;Database=libation;Username=me;PSW=s3cr3t")]
	[DataRow("Host=db.local;Port=5433;Database=libation;Username=me;Password='x;s3cr3t'")]
	[DataRow("Host=db.local;Port=5433;Database=libation;Username=me;Password=\"x;s3cr3t\"")]
	public void copydb_shows_the_destination_without_its_password(string connectionString)
		=> Assert.AreEqual("Host=db.local;Port=5433;Database=libation;Username=me", CopyDbOptions.DescribeDestination(connectionString));

	[TestMethod]
	[DataRow("postgresql://me:s3cr3t@db.local/libation")]
	[DataRow("postgresql://me:s3cr3t@db.local/libation?sslmode=require")]
	[DataRow("host=db.local port=5433 password=s3cr3t")]
	[DataRow("Host=db.local;Port=s3cr3t")]
	public void copydb_does_not_show_a_connection_string_it_cannot_read(string connectionString)
		=> Assert.IsNull(CopyDbOptions.DescribeDestination(connectionString));

	[TestMethod]
	public async Task copydb_skips_links_to_a_permanently_deleted_book()
	{
		using var source = LibationContextFactory.CreateSqlite("Data Source=:memory:;Foreign Keys=False");
		await source.Database.OpenConnectionAsync();
		await source.Database.EnsureCreatedAsync();
		await source.Database.ExecuteSqlRawAsync("""INSERT INTO "Contributors" ("ContributorId", "Name") VALUES (7, 'Author')""");
		await source.Database.ExecuteSqlRawAsync("""INSERT INTO "BookContributor" ("BookId", "ContributorId", "Role", "Order") VALUES (1, 7, 1, 0), (2, 7, 1, 0)""");
		await source.Set<BookContributor>().LoadAsync();
		var author = await source.Contributors.SingleAsync(c => c.Name == "Author");

		// Adding the author also adds both links. Book 1 still exists, book 2 was deleted.
		using var destination = LibationContextFactory.CreateSqlite("Data Source=:memory:");
		destination.Contributors.Add(author);
		var skipped = CopyDbOptions.DetachOrphans<BookContributor>(destination, ("BookId", [1]), ("ContributorId", [7]));

		Assert.AreEqual(1, skipped);
		Assert.AreEqual(1, destination.ChangeTracker.Entries<BookContributor>().Single().Property<int>("BookId").CurrentValue);
	}

	[TestMethod]
	public void copydb_advances_the_identity_sequence_of_every_copied_table_with_a_generated_key()
	{
		using var context = LibationContextFactory.CreatePostgres("Host=localhost;Database=libation;Username=postgres");
		var columns = CopyDbOptions.GetIdentityColumns(context)
			.Select(c => (c.Table, c.Column))
			.ToHashSet();

		foreach (var expected in new[]
		{
			("Books", "BookId"),
			("Contributors", "ContributorId"),
			("Series", "SeriesId"),
			("Categories", "CategoryId"),
			("CategoryLadders", "CategoryLadderId"),
			("DownloadHistory", "DownloadHistoryId"),
			("DownloadAttemptFailures", "DownloadAttemptFailureId"),
			("Supplement", "SupplementId"),
		})
			Assert.Contains(expected, columns, $"missing identity column for {expected.Item1}.{expected.Item2}");

		// Junction tables have composite keys and no sequence.
		Assert.IsFalse(columns.Any(c => c.Table is "BookCategory" or "CategoryCategoryLadder"));
		Assert.AreEqual(8, columns.Count, string.Join(", ", columns.Select(c => $"{c.Table}.{c.Column}")));
	}
	[TestMethod]
	public async Task copydb_reads_the_category_category_ladder_links_with_their_position()
	{
		using var source = LibationContextFactory.CreateSqlite("Data Source=:memory:");
		await source.Database.OpenConnectionAsync();
		await source.Database.ExecuteSqlRawAsync("""CREATE TABLE "CategoryCategoryLadder" ("_categoriesCategoryId" INTEGER NOT NULL, "_categoryLaddersCategoryLadderId" INTEGER NOT NULL, "Position" INTEGER NOT NULL)""");
		await source.Database.ExecuteSqlRawAsync("""INSERT INTO "CategoryCategoryLadder" VALUES (7, 11, 0), (8, 11, 1)""");

		var links = await CopyDbOptions.ReadCategoryCategoryLaddersAsync(source);

		CollectionAssert.AreEquivalent(new[] { (7, 11, 0), (8, 11, 1) }, links);
	}

	[TestMethod]
	public async Task copydb_writes_the_category_category_ladder_links_with_their_position()
	{
		using var destination = LibationContextFactory.CreateSqlite("Data Source=:memory:;Foreign Keys=False");
		await destination.Database.OpenConnectionAsync();
		await destination.Database.EnsureCreatedAsync();

		await CopyDbOptions.InsertCategoryCategoryLaddersAsync(destination, [(7, 11, 1), (8, 11, 0), (8, 12, 3)]);

		var links = await CopyDbOptions.ReadCategoryCategoryLaddersAsync(destination);
		CollectionAssert.AreEquivalent(new[] { (7, 11, 1), (8, 11, 0), (8, 12, 3) }, links);
	}

}
