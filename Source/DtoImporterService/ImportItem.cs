using AudibleApi.Common;

namespace DtoImporterService;

public record ImportItem(Item DtoItem, string AccountId, string LocaleName)
{
	/// <summary>True when this title came from the Audible wishlist and is not in the owned library.</summary>
	public bool IsWishList { get; init; }

	public override string ToString() => $"[{DtoItem.ProductId}] {DtoItem.Title}";
}
