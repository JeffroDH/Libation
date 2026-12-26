using CommandLine;
using DataLayer;
using LibationFileManager;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LibationCli;

[Verb("copydb", HelpText = "Copy the local sqlite database to postgres.")]
public class CopyDbOptions : OptionsBase
{
	[Option(shortName: 'c', longName: "connectionString", HelpText = "Postgres Database connection string")]
	public string? PostgresConnectionString { get; set; }
	protected override async Task ProcessAsync()
	{
		var srcConnectionString = SqliteStorage.ConnectionString;
		var destConnectionString = PostgresConnectionString ?? Configuration.Instance.PostgresqlConnectionString;
		if (string.IsNullOrEmpty(destConnectionString))
		{
			Console.Error.WriteLine("Postgres connection string is not set. Please provide it using --connectionString or set it in the configuration.");
			Environment.ExitCode = (int)ExitCode.RunTimeError;
			return;
		}

		if (DescribeDestination(destConnectionString) is not string shownDestination)
		{
			Console.Error.WriteLine("The Postgres connection string could not be read. Expected a form like: Host=localhost;Port=5432;Database=libation;Username=libation;Password=...");
			Environment.ExitCode = (int)ExitCode.RunTimeError;
			return;
		}

		Console.WriteLine("Copying database to Postgres...");
		Console.WriteLine("Source: " + srcConnectionString);
		Console.WriteLine("Destination: " + shownDestination);
		Console.WriteLine();

		using var source = LibationContextFactory.CreateSqlite(srcConnectionString);
		using var destination = LibationContextFactory.CreatePostgres(destConnectionString);

		await LibationContextFactory.ApplyMigrationsAsync(source, SqliteStorage.DatabasePath);

		try
		{
			Console.WriteLine("Creating destination database...");
			await LibationContextFactory.ApplyMigrationsAsync(destination, null);
			Console.WriteLine("Destination database recreated.");
			Console.WriteLine();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"Error recreating destination database: {ex}");
			Environment.ExitCode = (int)ExitCode.RunTimeError;
			return;
		}

		try
		{
			// Load all data from source with all navigation properties
			// EF Core will track all relationships automatically
			Console.WriteLine("Loading data from source database...");

			var books = await source.Books
				.AsNoTracking()
				.Include(b => b.UserDefinedItem)
				.Include(b => b.Supplements)
				.ToListAsync();
			Console.WriteLine($"Loaded {books.Count} books");

			var libraryBooks = await source.LibraryBooks.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {libraryBooks.Count} library books");

			var contributors = await source.Contributors.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {contributors.Count} contributors");

			var series = await source.Series.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {series.Count} series");

			var categories = await source.Categories.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {categories.Count} categories");

			var categoryLadders = await source.CategoryLadders.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {categoryLadders.Count} category ladders");

			// Load junction tables explicitly
			var bookContributors = await source.Set<BookContributor>().AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {bookContributors.Count} book-contributor links");

			var seriesBooks = await source.Set<SeriesBook>().AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {seriesBooks.Count} series-book links");

			var bookCategories = await source.Set<BookCategory>().AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {bookCategories.Count} book-category links");

			var categoryCategoryLadders = await ReadCategoryCategoryLaddersAsync(source);
			Console.WriteLine($"Loaded {categoryCategoryLadders.Count} category-category links");

			var downloadHistory = await source.DownloadHistory.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {downloadHistory.Count} download history rows");

			var downloadAttemptFailures = await source.DownloadAttemptFailures.AsNoTracking().ToListAsync();
			Console.WriteLine($"Loaded {downloadAttemptFailures.Count} download attempt failures");

			Console.WriteLine();
			Console.WriteLine("Copying data to destination database...");

			// Add everything to destination context
			// Order matters due to foreign keys: independent tables first
			destination.Contributors.AddRange(contributors.Where(c => !c.IsEmpty));
			destination.Series.AddRange(series);
			destination.Categories.AddRange(categories);
			destination.CategoryLadders.AddRange(categoryLadders);
			destination.Books.AddRange(books);
			destination.LibraryBooks.AddRange(libraryBooks);
			destination.DownloadHistory.AddRange(downloadHistory);
			destination.DownloadAttemptFailures.AddRange(downloadAttemptFailures);

			// Add junction tables
			destination.Set<BookContributor>().AddRange(bookContributors);
			destination.Set<SeriesBook>().AddRange(seriesBooks);
			destination.Set<BookCategory>().AddRange(bookCategories);

			// SQLite doesn't enforce foreign keys here, so permanently deleting a book leaves its links behind.
			// Postgres rejects those rows.
			var bookIds = KeyValues(source, books, "BookId");
			var categoryIds = KeyValues(source, categories, "CategoryId");
			var ladderIds = KeyValues(source, categoryLadders, "CategoryLadderId");
			var orphans = DetachOrphans<BookContributor>(destination, ("BookId", bookIds), ("ContributorId", KeyValues(source, contributors, "ContributorId")))
				+ DetachOrphans<SeriesBook>(destination, ("BookId", bookIds), ("SeriesId", KeyValues(source, series, "SeriesId")))
				+ DetachOrphans<BookCategory>(destination, ("BookId", bookIds), ("CategoryLadderId", ladderIds))
				+ categoryCategoryLadders.RemoveAll(link => !categoryIds.Contains(link.CategoryId) || !ladderIds.Contains(link.CategoryLadderId));
			if (orphans > 0)
				Console.WriteLine($"Skipped {orphans} link(s) to books or other rows that no longer exist");

			// Save all changes before inserting rows that reference the categories they point at
			await destination.SaveChangesAsync();

			await InsertCategoryCategoryLaddersAsync(destination, categoryCategoryLadders);

			await ResetIdentitySequencesAsync(destination);

			Console.WriteLine("All data copied successfully.");
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"Error copying database: {ex}");
			Environment.ExitCode = (int)ExitCode.RunTimeError;
			return;
		}

		Console.WriteLine();
		Console.WriteLine("Database copy completed successfully.");
	}

	/// <summary>
	/// The Category &lt;-&gt; CategoryLadder link table has no DbSet and has to be read through SQL. Without these
	/// rows every copied ladder has no categories. Copy each link's Position too: it is the category's order
	/// within the ladder and decides which category is the lowest one.
	/// </summary>
	internal static async Task<List<(int CategoryId, int CategoryLadderId, int Position)>> ReadCategoryCategoryLaddersAsync(LibationContext source)
		=> (await source.Database
			.SqlQueryRaw<CategoryCategoryLadderLink>(
				"SELECT \"_categoriesCategoryId\" AS \"CategoryId\", \"_categoryLaddersCategoryLadderId\" AS \"CategoryLadderId\", \"Position\" AS \"Position\" FROM \"CategoryCategoryLadder\"")
			.ToListAsync())
			.Select(link => (link.CategoryId, link.CategoryLadderId, link.Position))
			.ToList();

	/// <summary>
	/// Inserts the Category &lt;-&gt; CategoryLadder links, Position included, in batches inside one transaction:
	/// 240k+ individual autocommitted INSERTs take over an hour due to per-statement round trips and fsyncs.
	/// </summary>
	internal static async Task InsertCategoryCategoryLaddersAsync(LibationContext destination, IReadOnlyList<(int CategoryId, int CategoryLadderId, int Position)> links)
	{
		const int batchSize = 1000;
		await using var transaction = await destination.Database.BeginTransactionAsync();
		for (var offset = 0; offset < links.Count; offset += batchSize)
		{
			var end = Math.Min(offset + batchSize, links.Count);
			var values = string.Join(", ",
				links
					.Skip(offset)
					.Take(end - offset)
					.Select(link => $"({link.CategoryId}, {link.CategoryLadderId}, {link.Position})"));
#pragma warning disable EF1002 // values are strictly int literals (CategoryId, CategoryLadderId, Position)
			await destination.Database.ExecuteSqlRawAsync(
				$"INSERT INTO \"CategoryCategoryLadder\" (\"_categoriesCategoryId\", \"_categoryLaddersCategoryLadderId\", \"Position\") VALUES {values}");
#pragma warning restore EF1002
		}
		await transaction.CommitAsync();
	}

	/// <summary>Key properties are internal to DataLayer, so read them through the model.</summary>
	private static HashSet<int> KeyValues<T>(LibationContext source, IEnumerable<T> rows, string key) where T : class
		=> rows.Select(row => source.Entry(row).Property<int>(key).CurrentValue).ToHashSet();

	/// <summary>
	/// Stop the context from saving links that point at a row that was not loaded. Returns how many there were.
	/// Leaving them out of AddRange is not enough: EF also adds them through the navigation properties of the row they still point at.
	/// </summary>
	internal static int DetachOrphans<TLink>(LibationContext destination, params (string ForeignKey, HashSet<int> LoadedIds)[] parents) where TLink : class
	{
		var orphans = destination.ChangeTracker.Entries<TLink>()
			.Where(link => parents.Any(parent => !parent.LoadedIds.Contains(link.Property<int>(parent.ForeignKey).CurrentValue)))
			.ToList();
		foreach (var orphan in orphans)
			orphan.State = EntityState.Detached;
		return orphans.Count;
	}

	/// <summary>
	/// The parts of a connection string that are safe to print. The console output also goes to the log file, so
	/// nothing but known fields is shown. Returns null when the string can't be read.
	/// </summary>
	internal static string? DescribeDestination(string connectionString)
	{
		try
		{
			var parsed = new NpgsqlConnectionStringBuilder(connectionString);
			string?[] shown = [parsed.Host, parsed.Database, parsed.Username];

			// "host=x password=y", separated by spaces, is read as one host name that contains the password.
			return shown.Any(value => value?.Contains('=') is true)
				? null
				: $"Host={parsed.Host};Port={parsed.Port};Database={parsed.Database};Username={parsed.Username}";
		}
		catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException)
		{
			return null;
		}
	}

	/// <summary>
	/// Rows added to a PostgreSQL identity column keep the explicit ids that SQLite assigned, which leaves
	/// the identity sequence at 1: the first row Libation inserts after copydb then reuses an existing id.
	/// Advance every generated single-column key sequence past the copied data. A table with no ids above 0 (the
	/// seeded empty contributor is -1) keeps its sequence at the start.
	/// </summary>
	private static async Task ResetIdentitySequencesAsync(LibationContext destination)
	{
		foreach (var (schema, table, column) in GetIdentityColumns(destination))
		{
			var qualifiedTable = string.IsNullOrEmpty(schema) ? QuoteIdentifier(table!) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table!)}";
			var sequenceRelation = string.IsNullOrEmpty(schema) ? QuoteIdentifier(table!) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table!)}";
			var sql = $"""
				SELECT setval(
					pg_get_serial_sequence('{sequenceRelation.Replace("'", "''")}', '{column.Replace("'", "''")}'),
					GREATEST(MAX({QuoteIdentifier(column)}), 1),
					COALESCE(MAX({QuoteIdentifier(column)}) >= 1, FALSE))
				FROM {qualifiedTable}
				""";
			await destination.Database.ExecuteSqlRawAsync(sql);
		}
	}

	/// <summary>The single-column generated keys that PostgreSQL fills from an identity sequence.</summary>
	internal static IReadOnlyList<(string? Schema, string Table, string Column)> GetIdentityColumns(LibationContext destination)
		=> destination.Model.GetEntityTypes()
			.Select(entity =>
			{
				var table = entity.GetTableName();
				var key = entity.FindPrimaryKey();
				if (table is null || key is null || key.Properties.Count != 1)
					return default;

				var property = key.Properties[0];
				var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
				if (property.ValueGenerated != ValueGenerated.OnAdd || (clrType != typeof(int) && clrType != typeof(long)))
					return default;

				return (Schema: entity.GetSchema(), Table: table, Column: property.GetColumnName());
			})
			.Where(column => column.Table is not null)
			.Distinct()
			.ToList();

	private static string QuoteIdentifier(string identifier)
		=> "\"" + identifier.Replace("\"", "\"\"") + "\"";

	private sealed class CategoryCategoryLadderLink
	{
		public int CategoryId { get; set; }
		public int CategoryLadderId { get; set; }
		public int Position { get; set; }
	}
}
