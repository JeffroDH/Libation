using AudibleApi.Common;
using AudibleUtilities;
using DataLayer;
using Dinah.Core.Collections.Generic;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DtoImporterService;

public class CategoryImporter : ItemsImporterBase
{
	protected override IValidator Validator => new ClearValidator();

	private Dictionary<string, Category> CategoryCache { get; set; } = new();

	// Ladders by their ordered category ids. Looking a ladder up must not scan (and order) every ladder in the library.
	private Dictionary<string, DataLayer.CategoryLadder> LadderIndex { get; set; } = new();

	private const char LadderKeySeparator = '\u001f';

	public CategoryImporter(LibationContext context) : base(context) { }

	private static string LadderKey(IEnumerable<string?> categoryIds)
		=> string.Join(LadderKeySeparator, categoryIds);

	private static string LadderKey(DataLayer.CategoryLadder ladder)
		=> LadderKey(ladder.Categories.Select(category => category.AudibleCategoryId));

	/// <summary>Finds the ladder whose categories, in order, are <paramref name="categoryIds"/>, or null if there is none.</summary>
	public DataLayer.CategoryLadder? FindLadder(IEnumerable<string?> categoryIds)
		=> LadderIndex.TryGetValue(LadderKey(categoryIds), out var ladder) ? ladder : null;

	protected override int DoImport(IEnumerable<ImportItem> importItems)
	{
		// load db existing => .Local
		loadLocal_categories();

		// upsert
		var categoryLadders = importItems.SelectMany(i => GetUsableLadders(i.DtoItem)).ToList();

		var qtyNew = upsertCategories(categoryLadders);
		return qtyNew;
	}

	/// <summary>
	/// The item's category ladders without the categories that lack an id or a name. A ladder with none left is dropped.
	/// A category repeated within a ladder is kept only at its first position.
	/// </summary>
	internal static IEnumerable<Ladder[]> GetUsableLadders(Item item)
		=> (item.CategoryLadders ?? [])
		.Select(cl => (cl?.Ladder ?? [])
			.OfType<Ladder>()
			.Where(l => !string.IsNullOrWhiteSpace(l.CategoryId) && !string.IsNullOrWhiteSpace(l.CategoryName))
			.DistinctBy(l => l.CategoryId)
			.ToArray())
		.Where(l => l.Length > 0);

	private void loadLocal_categories()
	{
		// load existing => local
		// Databases written by older versions may contain the same ladder several times. Equal ladders have the
		// same order, so either of them is a valid lookup result.
		var ladders = DbContext.GetCategoryLadders().ToList();
		LadderIndex = new();
		foreach (var ladder in ladders)
			LadderIndex[LadderKey(ladder)] = ladder;
		CategoryCache = ladders.SelectMany(cl => cl.Categories).ToDictionarySafe(c => c.AudibleCategoryId);
	}

	// only use after loading contributors => local
	private int upsertCategories(List<Ladder[]> ladders)
	{
		var qtyNew = 0;

		foreach (var ladder in ladders)
		{
			var categories = new List<Category>(ladder.Length);

			for (var i = 0; i < ladder.Length; i++)
			{
				var id = ladder[i].CategoryId!;
				var name = ladder[i].CategoryName!;

				if (!CategoryCache.TryGetValue(id, out var category))
				{
					category = addCategory(id, name);
				}

				category.Name = name; // update name if changed
				categories.Add(category);
			}

			if (FindLadder(categories.Select(c => c.AudibleCategoryId)) is null)
			{
				addCategoryLadder(new DataLayer.CategoryLadder(categories));
				qtyNew++;
			}
		}

		return qtyNew;
	}

	private DataLayer.CategoryLadder addCategoryLadder(DataLayer.CategoryLadder categoryList)
	{
		try
		{
			var entityEntry = DbContext.CategoryLadders.Add(categoryList);
			var entity = entityEntry.Entity;

			LadderIndex[LadderKey(entity)] = entity;
			return entity;
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Error adding category ladder.");
			throw;
		}
	}

	private Category addCategory(string id, string name)
	{
		try
		{
			var category = new Category(new AudibleCategoryId(id), name);

			var entityEntry = DbContext.Categories.Add(category);
			var entity = entityEntry.Entity;

			CategoryCache.Add(entity.AudibleCategoryId, entity);
			return entity;
		}
		catch (Exception ex)
		{
			Serilog.Log.Logger.Error(ex, "Error adding category. {@DebugInfo}", new { id, name });
			throw;
		}
	}
}
