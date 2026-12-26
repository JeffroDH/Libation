using Dinah.Core;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DataLayer;

public class CategoryLadder : IEquatable<CategoryLadder>
{
	internal int CategoryLadderId { get; private set; }

	/// <summary>Link rows to the ladder's categories. Each row stores the category's position in the ladder.</summary>
	internal List<CategoryLadderCategory> CategoriesLink { get; private set; } = new();

	private ReadOnlyCollection<Category>? _categoriesReadOnly;
	/// <summary>The ladder's categories ordered by their persisted <see cref="CategoryLadderCategory.Position"/>, from broadest to deepest.</summary>
	public ReadOnlyCollection<Category> Categories
	{
		get
		{
			var ordered = CategoriesLink.OrderBy(link => link.Position).Select(link => link.Category).ToList();
			if (_categoriesReadOnly?.SequenceEqual(ordered) is not true)
				_categoriesReadOnly = ordered.AsReadOnly();
			return _categoriesReadOnly;
		}
	}

	internal HashSet<BookCategory>? _booksLink;
	public IEnumerable<BookCategory>? BooksLink => _booksLink?.ToList();

	private CategoryLadder() { }
	public CategoryLadder(List<Category> categories)
	{
		ArgumentValidator.EnsureNotNull(categories, nameof(categories));
		ArgumentValidator.EnsureGreaterThan(categories.Count, nameof(categories), 0);
		if (categories.Distinct().Count() != categories.Count)
			throw new ArgumentException("A category ladder cannot list the same category more than once.", nameof(categories));
		_booksLink = new HashSet<BookCategory>();
		CategoriesLink = categories.Select((category, position) => new CategoryLadderCategory(this, category, position)).ToList();
	}

	public override int GetHashCode()
	{
		HashCode hashCode = default;
		foreach (var category in Categories)
			hashCode.Add(category.AudibleCategoryId);
		return hashCode.ToHashCode();
	}

	public bool Equals(CategoryLadder? other)
		=> other is not null
		&& Equals(other.Categories.Select(c => c.AudibleCategoryId));

	public bool Equals(IEnumerable<string?>? categoryIds)
		=> categoryIds is not null
		&& Categories.Select(c => c.AudibleCategoryId).SequenceEqual(categoryIds);

	public override bool Equals(object? obj)
		=> obj is CategoryLadder other && Equals(other);

	public override string ToString() => string.Join(" > ", Categories.Select(c => c.Name));
}