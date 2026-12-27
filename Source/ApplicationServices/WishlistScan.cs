using AudibleApi;
using AudibleApi.Common;
using AudibleUtilities;
using Dinah.Core;
using DtoImporterService;
using LibationFileManager;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ApplicationServices;

/// <summary>Audible endpoints used while merging a wishlist into a library scan.</summary>
public interface IWishlistScanApi
{
	Task<List<string>> GetWishlistAsinsAsync();
	Task<List<Item>> GetCatalogProductsAsync(IReadOnlyList<string> asins);
	Task<bool> AddItemToLibraryAsync(string asin);
	Task<Item?> GetLibraryBookAsync(string asin);
}

internal sealed class ApiExtendedWishlistScanApi(ApiExtended apiExtended) : IWishlistScanApi
{
	public Task<List<string>> GetWishlistAsinsAsync() => apiExtended.GetWishlistAsinsAsync();

	public Task<List<Item>> GetCatalogProductsAsync(IReadOnlyList<string> asins)
		=> apiExtended.GetCatalogProductsAsync(asins);

	public Task<bool> AddItemToLibraryAsync(string asin) => apiExtended.Api.AddItemToLibraryAsync(asin);

	public async Task<Item?> GetLibraryBookAsync(string asin)
		=> await apiExtended.Api.GetLibraryBookAsync(asin, LibraryOptions.ResponseGroupOptions.ALL_OPTIONS);
}

/// <summary>Result of merging wishlist titles into an owned-library scan.</summary>
public sealed record WishlistScanMerge(
	List<Item> OwnedItems,
	List<Item> WishlistOnlyItems);

/// <summary>
/// Fetches the Audible wishlist, hydrates catalog metadata, optionally adds Plus titles to the library,
/// and keeps <c>/1.0/library</c> ahead of <c>/1.0/wishlist</c>.
/// </summary>
public static class WishlistScan
{
	public const int LibraryPollAttempts = 5;
	public static readonly TimeSpan LibraryPollDelay = TimeSpan.FromMilliseconds(500);

	public static Task<WishlistScanMerge> MergeAsync(
		ApiExtended apiExtended,
		List<Item> ownedItems,
		bool autoAddPlusWishlistBooks)
		=> MergeAsync(
			new ApiExtendedWishlistScanApi(apiExtended),
			ownedItems,
			apiExtended.LibraryAsinsFromLastScan,
			autoAddPlusWishlistBooks);

	public static async Task<WishlistScanMerge> MergeAsync(
		IWishlistScanApi api,
		List<Item> ownedItems,
		IReadOnlySet<string> libraryAsins,
		bool autoAddPlusWishlistBooks,
		Func<TimeSpan, Task>? delayAsync = null)
	{
		ArgumentValidator.EnsureNotNull(api, nameof(api));
		ArgumentValidator.EnsureNotNull(ownedItems, nameof(ownedItems));
		ArgumentValidator.EnsureNotNull(libraryAsins, nameof(libraryAsins));

		delayAsync ??= Task.Delay;

		List<string> wishlistAsins;
		try
		{
			wishlistAsins = await api.GetWishlistAsinsAsync();
		}
		catch (Exception ex)
		{
			Log.Logger.Error(ex, "Could not read the Audible wishlist. The owned library scan will still be imported.");
			return new(ownedItems, []);
		}

		var ownedAsins = ownedItems
			.Select(i => i.Asin)
			.OfType<string>()
			.ToHashSet(StringComparer.OrdinalIgnoreCase);
		ownedAsins.UnionWith(libraryAsins);

		var wishlistOnlyAsins = wishlistAsins
			.Where(asin => !ownedAsins.Contains(asin))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

		if (wishlistOnlyAsins.Count == 0)
			return new(ownedItems, []);

		List<Item> catalogItems;
		try
		{
			catalogItems = await api.GetCatalogProductsAsync(wishlistOnlyAsins);
		}
		catch (Exception ex)
		{
			Log.Logger.Error(ex, "Could not hydrate wishlist catalog products. Wishlist titles will be skipped for this scan.");
			return new(ownedItems, []);
		}

		var remainingWishlist = new List<Item>();
		var autoAddedPlus = 0;
		foreach (var item in catalogItems)
		{
			if (item.Asin is not string asin || ownedAsins.Contains(asin))
				continue;

			if (autoAddPlusWishlistBooks && IsPlusEligible(item))
			{
				var added = await TryAddPlusTitleAsync(api, item, delayAsync);
				if (added is not null)
				{
					ownedItems.Add(added);
					ownedAsins.Add(asin);
					autoAddedPlus++;
					continue;
				}
			}

			remainingWishlist.Add(item);
		}

		Log.Logger.Information("Wishlist scan tally. {@DebugInfo}", new
		{
			WishlistAsins = wishlistAsins.Count,
			WishlistOnly = remainingWishlist.Count,
			AutoAddedPlus = autoAddedPlus
		});

		return new(ownedItems, remainingWishlist);
	}

	public static List<ImportItem> ToImportItems(
		IEnumerable<Item> ownedItems,
		IEnumerable<Item> wishlistOnlyItems,
		string accountId,
		string localeName)
	{
		var importItems = ownedItems.Select(d => new ImportItem(d, accountId, localeName)).ToList();
		importItems.AddRange(wishlistOnlyItems.Select(d => new ImportItem(d, accountId, localeName) { IsWishList = true }));
		return importItems;
	}

	internal static bool IsPlusEligible(Item item)
		=> item.Plans?.Any(p => p.IsAyce) is true || item.IsAyce is true;

	private static async Task<Item?> TryAddPlusTitleAsync(IWishlistScanApi api, Item catalogItem, Func<TimeSpan, Task> delayAsync)
	{
		if (catalogItem.Asin is not string asin)
			return null;

		try
		{
			if (!await api.AddItemToLibraryAsync(asin))
			{
				Log.Logger.Information("Audible did not add wishlist Plus title {Asin} to the library. Leaving it as a wishlist item.", asin);
				return null;
			}
		}
		catch (Exception ex)
		{
			Log.Logger.Warning(ex, "Could not add wishlist Plus title {Asin} to the library. Leaving it as a wishlist item.", asin);
			return null;
		}

		for (var tryCount = 0; tryCount < LibraryPollAttempts; tryCount++)
		{
			await delayAsync(LibraryPollDelay);
			try
			{
				if (await api.GetLibraryBookAsync(asin) is Item libraryItem)
					return libraryItem;
			}
			catch (Exception ex)
			{
				Log.Logger.Debug(ex, "Library poll {Attempt} for newly added Plus title {Asin} did not return the book yet.", tryCount + 1, asin);
			}
		}

		Log.Logger.Warning("Added wishlist Plus title {Asin} to the Audible library, but /1.0/library did not return it yet. It will be imported on the next scan.", asin);
		return catalogItem;
	}
}
