using Dinah.Core;
using System;

namespace DataLayer;

/// <summary>
/// One category in a <see cref="CategoryLadder"/>, carrying its zero-based position in the ladder.
/// Persisting the position keeps a ladder's category order independent of database row order.
/// </summary>
public class CategoryLadderCategory
{
	internal int CategoryId { get; private set; }
	internal int CategoryLadderId { get; private set; }

	/// <summary>Zero-based position of the category in its ladder, from broadest (0) to deepest.</summary>
	public int Position { get; private set; }

	public Category Category { get; private set; }
	public CategoryLadder CategoryLadder { get; private set; }

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
	private CategoryLadderCategory() { }
#pragma warning restore CS8618

	internal CategoryLadderCategory(CategoryLadder categoryLadder, Category category, int position)
	{
		if (position < 0)
			throw new ArgumentOutOfRangeException(nameof(position), position, "Position must not be negative.");

		CategoryLadder = ArgumentValidator.EnsureNotNull(categoryLadder, nameof(categoryLadder));
		Category = ArgumentValidator.EnsureNotNull(category, nameof(category));
		Position = position;
	}
}