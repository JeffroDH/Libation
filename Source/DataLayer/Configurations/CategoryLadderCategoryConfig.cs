using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataLayer.Configurations;

internal class CategoryLadderCategoryConfig : IEntityTypeConfiguration<CategoryLadderCategory>
{
	public void Configure(EntityTypeBuilder<CategoryLadderCategory> entity)
	{
		// Map to the table and column names EF used for the former implicit many-to-many relationship,
		// so the migration only has to add Position and existing rows are kept.
		entity.ToTable("CategoryCategoryLadder");
		entity.HasKey(clc => new { clc.CategoryId, clc.CategoryLadderId });

		entity.Property(clc => clc.CategoryId).HasColumnName("_categoriesCategoryId");
		entity.Property(clc => clc.CategoryLadderId).HasColumnName("_categoryLaddersCategoryLadderId");

		entity.HasIndex(clc => clc.CategoryLadderId);

		entity
			.HasOne(clc => clc.Category)
			.WithMany(c => c.LaddersLink)
			.HasForeignKey(clc => clc.CategoryId);

		entity
			.HasOne(clc => clc.CategoryLadder)
			.WithMany(cl => cl.CategoriesLink)
			.HasForeignKey(clc => clc.CategoryLadderId);
	}
}