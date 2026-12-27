using AudibleUtilities;
using DataLayer;
using Dinah.Core;
using Dinah.Core.Collections.Generic;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DtoImporterService;

public class LibraryBookImporter : ItemsImporterBase
{
	protected override IValidator Validator => new LibraryValidator();

	private BookImporter bookImporter { get; }

	private IReadOnlySet<string> incompleteAccountIds { get; }
	private bool scanWishlist { get; }

	/// <param name="incompleteAccountIds">
	/// Accounts that could not be read completely. A book may still be available there, so none of their existing
	/// books are marked absent.
	/// </param>
	/// <param name="scanWishlist">
	/// When true, wishlist-only titles missing from this scan are removed. When false, previously imported
	/// wishlist titles are left alone so an owned-library scan cannot treat them as gone.
	/// </param>
	public LibraryBookImporter(LibationContext context, IReadOnlySet<string> incompleteAccountIds, bool scanWishlist = false) : base(context)
	{
		bookImporter = new BookImporter(DbContext);
		this.incompleteAccountIds = incompleteAccountIds;
		this.scanWishlist = scanWishlist;
	}

	protected override int DoImport(IEnumerable<ImportItem> importItems)
	{
		bookImporter.Import(importItems);

		var qtyNew = upsertLibraryBooks(importItems);
		return qtyNew;
	}

	private int upsertLibraryBooks(IEnumerable<ImportItem> importItems)
	{
		// technically, we should be able to have duplicate books from separate accounts.
		// this would violate the current pk and would be difficult to deal with elsewhere:
		// - what to show in the grid
		// - which to consider liberated
		//
		// sqlite cannot alter pk. the work around is an extensive headache
		// - update: now possible in .net5/efcore5
		//
		// currently, inserting LibraryBook will throw error if the same book is in multiple accounts for the same region.
		//
		// CURRENT SOLUTION: don't re-insert


		//When Books are upserted during the BookImporter run, they are linked to their LibraryBook in the DbContext
		//instance. If a LibraryBook has a null book here, that means it's Book was not imported during by BookImporter.
		//There should never be duplicates, but this is defensive.
		var existingEntries = DbContext.LibraryBooks.AsEnumerable().Where(l => l.Book is not null).ToDictionarySafe(l => l.Book.AudibleProductId);

		//If importItems are contains duplicates by asin, keep the Item that's "available"
		var uniqueImportItems = ToDictionarySafe(importItems, dto => dto.DtoItem.ProductId ?? string.Empty, tieBreak);

		int qtyNew = 0;
		foreach (var item in uniqueImportItems.Values)
		{
			if (item.DtoItem.ProductId is null)
				continue;
			if (existingEntries.TryGetValue(item.DtoItem.ProductId, out LibraryBook? existing))
			{
				//An account that was not completely read may have an available copy, which tieBreak would have picked
				if (isUnavailable(item) && (incompleteAccountIds.Contains(item.AccountId) || incompleteAccountIds.Contains(existing.Account)))
					continue;

				if (existing.Account != item.AccountId)
				{
					//Book is absent from the existing LibraryBook's account. Use the alternate account.
					existing.SetAccount(item.AccountId);
				}

				existing.AbsentFromLastScan = item.IsWishList ? false : isUnavailable(item);
			}
			else
			{
				existing = new LibraryBook(
					bookImporter.Cache[item.DtoItem.ProductId],
					item.DtoItem.DateAdded == default ? DateTime.UtcNow : item.DtoItem.DateAdded,
					item.AccountId)
				{
					AbsentFromLastScan = item.IsWishList ? false : isUnavailable(item)
				};

				try
				{
					DbContext.LibraryBooks.Add(existing);
					qtyNew++;
				}
				catch (Exception ex)
				{
					Serilog.Log.Logger.Error(ex, "Error adding library book. {@DebugInfo}", new { existing.Book, existing.Account });
				}
			}

			existing.SetIncludedUntil(item.DtoItem.GetExpirationDate());
			existing.SetIsAudiblePlus(item.IsWishList
				? item.DtoItem.Plans?.Any(p => p.IsAyce) is true || item.DtoItem.IsAyce is true
				: item.DtoItem.IsAyce is true);

			// Wishlist saves must never look like a liberated owned book. When a title later becomes
			// owned, it has to stay pending so the full audiobook can still be downloaded.
			if (existing.IsWishList && !item.IsWishList && existing.Book is Book ownedBook)
				ownedBook.UserDefinedItem.BookStatus = LiberatedStatus.NotLiberated;

			existing.IsWishList = item.IsWishList;
		}

		var completelyScannedAccounts = importItems.Select(i => i.AccountId).Except(incompleteAccountIds).ToHashSet();
		var allInCompletelyScannedAccounts = DbContext.LibraryBooks.Where(lb => completelyScannedAccounts.Contains(lb.Account)).ToArray();

		if (bookImporter.LoadedEntireLibrary)
		{
			//If the entire library was loaded, all Books should be loaded onto their LibraryBook. HOWEVER,
			//a malformed Database may have a LibraryBook with a BookID that doesn't match any Book in the
			//Books table. In this case, the Books property will still be null we should also mark those
			//LibraryBooks as absent.
			//Find LibraryBooks which have a Book but weren't found in the import, and mark them as absent.
			foreach (var absentBook in allInCompletelyScannedAccounts.Where(lb => lb.Book?.AudibleProductId is not string asin || !uniqueImportItems.ContainsKey(asin)))
			{
				if (absentBook.IsWishList)
				{
					if (scanWishlist)
						removeWishlistBook(absentBook);
					continue;
				}

				absentBook.AbsentFromLastScan = true;
			}
		}
		else
		{
			//If an existing Book wasn't found in the import, the owning LibraryBook's Book will be null.
			//Only change AbsentFromLastScan for LibraryBooks of accounts that were completely scanned.
			foreach (var nullBook in allInCompletelyScannedAccounts.Where(lb => lb.Book is null && lb.Account.In(completelyScannedAccounts)))
			{
				if (nullBook.IsWishList)
				{
					if (scanWishlist)
						removeWishlistBook(nullBook);
					continue;
				}

				nullBook.AbsentFromLastScan = true;
			}
		}

		return qtyNew;
	}

	private static Dictionary<TKey, TSource> ToDictionarySafe<TKey, TSource>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TSource, TSource> tieBreaker)
		where TKey : notnull
	{
		var dictionary = new Dictionary<TKey, TSource>();

		foreach (TSource newItem in source)
		{
			TKey key = keySelector(newItem);

			dictionary[key]
				= dictionary.TryGetValue(key, out TSource? existingItem)
				? tieBreaker(existingItem, newItem)
				: newItem;
		}
		return dictionary;
	}

	private static ImportItem tieBreak(ImportItem item1, ImportItem item2)
		=> isUnavailable(item1) && !isUnavailable(item2) ? item2 : item1;

	private static bool isUnavailable(ImportItem item)
		=> isFutureRelease(item) || isPlusTitleUnavailable(item);

	private static bool isFutureRelease(ImportItem item)
		=> item.DtoItem.IssueDate is DateTimeOffset dt && dt > DateTimeOffset.UtcNow;

	private static bool isPlusTitleUnavailable(ImportItem item)
		=> item.DtoItem.ContentType is null
		|| (item.DtoItem.IsAyce is true && item.DtoItem.Plans?.Any(p => p.IsAyce) is not true);

	private void removeWishlistBook(LibraryBook libraryBook)
	{
		if (libraryBook.Book is Book book)
			DbContext.Books.Remove(book);
		DbContext.LibraryBooks.Remove(libraryBook);
	}
}