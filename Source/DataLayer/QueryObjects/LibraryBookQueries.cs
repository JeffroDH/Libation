using Dinah.Core;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace DataLayer;

// only library importing should use tracking. All else should be NoTracking.
// only library importing should directly query Book. All else should use LibraryBook
public static class LibraryBookQueries
{
	/// <summary>The few columns it takes to count a book as backed up or not.</summary>
	public readonly record struct BackupState(string AudibleProductId, bool AbsentFromLastScan, LiberatedStatus BookStatus, LiberatedStatus? PdfStatus, bool HasPdf, bool IsWishList = false);

	private static Expression<Func<LibraryBook, bool>> IsUnLiberatedExpression { get; }
		= lb =>
		!lb.IsDeleted &&
		!lb.IsWishList &&
		!lb.AbsentFromLastScan &&
		(lb.Book.ContentType == ContentType.Product || lb.Book.ContentType == ContentType.Episode) &&
		(lb.Book.UserDefinedItem.PdfStatus == LiberatedStatus.NotLiberated || lb.Book.UserDefinedItem.BookStatus == LiberatedStatus.NotLiberated || lb.Book.UserDefinedItem.BookStatus == LiberatedStatus.PartialDownload);

	extension(LibationContext context)
	{
		/// <summary>Resolve detached selections to one context-owned instance per database key.</summary>
		public List<LibraryBook> GetTrackedLibraryBooks(IEnumerable<LibraryBook> selection)
		{
			var ids = selection.Select(lb => lb.BookId).Distinct().ToArray();
			return context.LibraryBooks.AsTracking().Include(lb => lb.Book).Where(lb => ids.Contains(lb.BookId)).ToList();
		}

		/// <summary>
		/// Bring the tags and ratings of detached copies up to date with the database. Their statuses are left alone,
		/// because a forced re-download marks its copy as pending without saving that.
		/// </summary>
		public void RefreshTagsAndRatings(IReadOnlyCollection<LibraryBook> selection)
		{
			// In chunks because each id is a query parameter and SQLite limits how many a query can have.
			var saved = selection.Select(lb => lb.BookId).Distinct().Chunk(1000)
				.SelectMany(ids => context.Books
					.AsNoTracking()
					.Where(b => ids.Contains(b.BookId))
					.Select(b => new { b.BookId, b.UserDefinedItem.Tags, b.UserDefinedItem.Rating }))
				.ToDictionary(b => b.BookId);

			foreach (var lb in selection)
			{
				if (!saved.TryGetValue(lb.BookId, out var current))
					continue;

				lb.Book.UserDefinedItem.Tags = current.Tags;
				if (current.Rating is { } rating)
					lb.Book.UserDefinedItem.UpdateRating(rating.OverallRating, rating.PerformanceRating, rating.StoryRating);
			}
		}

		//// tracking is a bad idea for main grid. it prevents anything else from updating entities unless getting them from the grid
		//public static List<LibraryBook> GetLibrary_Flat_WithTracking(this LibationContext context)
		//	=> context
		//		.Library
		//		.GetLibrary()
		//		.ToList();

		public List<LibraryBook> GetLibrary_Flat_NoTracking(bool includeParents = false)
			=> context.loadBooks(lb => !lb.IsDeleted && (lb.Book.ContentType != ContentType.Parent || includeParents));

		/// <summary>
		/// Loads books with everything <see cref="GetLibrary"/> includes, for reading many of them. EF reads the keys
		/// of the book again for each of its authors, series and categories, and tracks every one of them. Reading
		/// each table once and connecting the rows here takes a fraction of the time and memory.
		/// </summary>
		private List<LibraryBook> loadBooks(Expression<Func<LibraryBook, bool>> filter)
		{
			var query = context.LibraryBooks.AsNoTracking().Where(filter);
			var bookIds = query.Select(lb => lb.BookId);

			var libraryBooks = query.Include(lb => lb.Book).OrderBy(lb => lb.BookId).ToList();

			// The links before what they link to. A scan can write in between, and then a link is skipped if either
			// of its ends is not there.
			var contributorLinks = context.Set<BookContributor>().AsNoTracking().Where(l => bookIds.Contains(l.BookId)).OrderBy(l => l.BookId).ThenBy(l => l.ContributorId).ThenBy(l => l.Role).ToList();
			var seriesLinks = context.Set<SeriesBook>().AsNoTracking().Where(l => bookIds.Contains(l.BookId)).OrderBy(l => l.SeriesId).ThenBy(l => l.BookId).ToList();
			var categoryLinks = context.Set<BookCategory>().AsNoTracking().Where(l => bookIds.Contains(l.BookId)).OrderBy(l => l.BookId).ThenBy(l => l.CategoryLadderId).ToList();

			var contributors = context.Contributors.AsNoTracking().ToDictionary(c => c.ContributorId);
			var series = context.Series.AsNoTracking().ToDictionary(s => s.SeriesId);
			var ladders = context.GetCategoryLadders().AsNoTrackingWithIdentityResolution().ToDictionary(cl => cl.CategoryLadderId);

			var books = new Dictionary<int, Book>(libraryBooks.Count);
			foreach (var book in libraryBooks.Select(lb => lb.Book).Where(b => b is not null))
			{
				book.ContributorsLink = [];
				book._seriesLink = [];
				book.CategoriesLink = [];
				books.Add(book.BookId, book);
			}

			foreach (var link in contributorLinks)
				if (books.TryGetValue(link.BookId, out var book) && contributors.TryGetValue(link.ContributorId, out var contributor))
				{
					(link.Book, link.Contributor) = (book, contributor);
					book.ContributorsLink.Add(link);
					(contributor._booksLink ??= []).Add(link);
				}

			foreach (var link in seriesLinks)
				if (books.TryGetValue(link.BookId, out var book) && series.TryGetValue(link.SeriesId, out var s))
				{
					(link.Book, link.Series) = (book, s);
					book._seriesLink!.Add(link);
					(s._booksLink ??= []).Add(link);
				}

			foreach (var link in categoryLinks)
				if (books.TryGetValue(link.BookId, out var book) && ladders.TryGetValue(link.CategoryLadderId, out var ladder))
				{
					(link.Book, link.CategoryLadder) = (book, ladder);
					book.CategoriesLink.Add(link);
					(ladder._booksLink ??= []).Add(link);
				}

			return libraryBooks;
		}

		/// <summary>
		/// The <see cref="BackupState"/> of the same rows as <see cref="GetLibrary_Flat_NoTracking"/> without the
		/// podcast parents. No entities are loaded, which is most of the cost of reading a large library.
		/// </summary>
		public List<BackupState> GetBackupStates()
			=> context
			.LibraryBooks
			.AsNoTracking()
			.Where(lb => !lb.IsDeleted && !lb.IsWishList && lb.Book.ContentType != ContentType.Parent)
			.Select(lb => new BackupState(
				lb.Book.AudibleProductId,
				lb.AbsentFromLastScan,
				lb.Book.UserDefinedItem.BookStatus,
				lb.Book.UserDefinedItem.PdfStatus,
				lb.Book.Supplements.Any(),
				lb.IsWishList))
			.ToList();

		/// <summary>The books of a detached selection as they are in the database. Books in the trash are left out.</summary>
		public List<LibraryBook> GetSavedBooks(IEnumerable<LibraryBook> selection)
		{
			var ids = selection.Select(lb => lb.BookId).ToHashSet();

			// Looking up a book by id costs several times what reading it with the whole library does, and each id
			// is a query parameter, which databases limit.
			return ids.Count <= 100
				? context.LibraryBooks.AsNoTrackingWithIdentityResolution().GetLibrary().Where(lb => ids.Contains(lb.BookId)).ToList()
				: context.loadBooks(lb => !lb.IsDeleted).Where(lb => ids.Contains(lb.BookId)).ToList();
		}

		public LibraryBook? GetLibraryBook_Flat_NoTracking(string productId, bool caseSensative = true, string? account = null)
		{
			var libraryQuery
				= context
				.LibraryBooks
				.AsNoTrackingWithIdentityResolution()
				.GetLibrary();

			var matches = caseSensative
				? libraryQuery.Where(lb => lb.Book.AudibleProductId == productId)
				: libraryQuery.Where(lb => EF.Functions.Collate(lb.Book.AudibleProductId, "NOCASE") == productId);

			if (account is not null)
				matches = matches.Where(lb => lb.Account == account);

			return matches.FirstOrDefault();
		}

		public List<LibraryBook> GetUnLiberated_Flat_NoTracking()
			=> context.loadBooks(IsUnLiberatedExpression);

		public List<LibraryBook> GetDeletedLibraryBooks()
			//Return all parents so the trash bin grid can show podcasts beneath their parents
			=> context.loadBooks(lb => lb.IsDeleted || lb.Book.ContentType == ContentType.Parent);

		/// <summary>
		/// How many books a full search re-index writes: the same rows as
		/// <see cref="GetLibrary_Flat_NoTracking"/> without the podcast parents, which are stripped before
		/// indexing. A row count only; no entities are loaded, so this is cheap enough to check the index against.
		/// </summary>
		public int GetIndexableBookCount()
			=> context
			.LibraryBooks
			.AsNoTracking()
			.Count(lb => !lb.IsDeleted && lb.Book.ContentType != ContentType.Parent);

		/// <summary>Counts <see cref="LibraryBook"/> rows by <see cref="LibraryBook.IsDeleted"/> (no related entities loaded).</summary>
		public (int NotInTrash, int InTrash) GetLibraryBookCountsByTrashFlag()
		{
			var q = context.LibraryBooks.AsNoTracking();
			return (q.Count(lb => !lb.IsDeleted), q.Count(lb => lb.IsDeleted));
		}
	}

	extension(IQueryable<LibraryBook> library)
	{
		/// <summary>This is still IQueryable. YOU MUST CALL ToList() YOURSELF. Only for a few books: see loadBooks.</summary>
		public IQueryable<LibraryBook> GetLibrary()
			=> library
				.Where(lb => !lb.IsDeleted)
				// owned items are always loaded. eg: book.UserDefinedItem, book.Supplements
				.Include(le => le.Book).ThenInclude(b => b.SeriesLink).ThenInclude(sb => sb.Series)
				.Include(le => le.Book).ThenInclude(b => b.ContributorsLink).ThenInclude(c => c.Contributor)
				.Include(le => le.Book).ThenInclude(b => b.CategoriesLink).ThenInclude(bc => bc.CategoryLadder).ThenInclude(cl => cl.CategoriesLink).ThenInclude(link => link.Category);
	}

	extension(IEnumerable<LibraryBook> libraryBooks)
	{
		public IEnumerable<LibraryBook> UnLiberated()
			=> libraryBooks.Where(lb => lb.NeedsPdfDownload || lb.NeedsBookDownload);

		public IEnumerable<LibraryBook> ParentedEpisodes()
				=> libraryBooks.Where(lb => lb.Book.IsEpisodeParent()).SelectMany(libraryBooks.FindChildren);

		public IEnumerable<LibraryBook> FindOrphanedEpisodes()
			=> libraryBooks
				.Where(lb => lb.Book.IsEpisodeChild())
				.ExceptBy(
					libraryBooks
					.ParentedEpisodes()
					.Select(ge => ge.Book.AudibleProductId), ge => ge.Book.AudibleProductId);

		/// <summary>
		/// Books displayed as top-level rows: ordinary products plus episodes whose series parent
		/// is not in the database. Showing orphaned episodes here keeps a successfully imported
		/// title discoverable instead of silently hiding it from both grids.
		/// </summary>
		public IEnumerable<LibraryBook> StandaloneBooks()
			=> libraryBooks
				.Where(lb => lb.Book.IsProduct())
				.Concat(libraryBooks.FindOrphanedEpisodes());

		public IEnumerable<LibraryBook> FindChildren(LibraryBook parent)
			=> libraryBooks.Where(lb => lb.Book.IsEpisodeChild() && lb.HasSeriesId(parent.Book.AudibleProductId));

		public LibraryBook? FindSeriesParent(LibraryBook seriesEpisode)
		{
			if (seriesEpisode.Book.SeriesLink is null) return null;

			try
			{
				//Parent books will always have exactly 1 SeriesBook due to how
				//they are imported in ApiExtended.getChildEpisodesAsync()
				return libraryBooks.FirstOrDefault(
					lb =>
					lb.Book.IsEpisodeParent() &&
					seriesEpisode.Book.SeriesLink.Any(
						s => s.Series.AudibleSeriesId == lb.Book.SeriesLink.Single().Series.AudibleSeriesId));
			}
			catch (System.Exception ex)
			{
				Serilog.Log.Error(ex, "Query error in {0}", nameof(FindSeriesParent));
				return null;
			}
		}
	}

	extension(LibraryBook libraryBook)
	{
		public bool HasSeriesId(string audibleSeriesId) => libraryBook.Book.SeriesLink?.Any(s => s.Series.AudibleSeriesId.EqualsInsensitive(audibleSeriesId)) is true;
		public bool Downloadable => !libraryBook.IsWishList && !libraryBook.AbsentFromLastScan && libraryBook.Book.ContentType is ContentType.Product or ContentType.Episode;
		public bool NeedsPdfDownload => libraryBook.Downloadable && libraryBook.Book.UserDefinedItem.PdfStatus is LiberatedStatus.NotLiberated;
		public bool NeedsBookDownload => libraryBook.Downloadable && libraryBook.Book.UserDefinedItem.BookStatus is LiberatedStatus.NotLiberated or LiberatedStatus.PartialDownload;
	}
}
