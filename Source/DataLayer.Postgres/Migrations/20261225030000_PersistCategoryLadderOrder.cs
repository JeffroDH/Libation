using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class PersistCategoryLadderOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "CategoryCategoryLadder",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Until now the join table had no order column. Existing rows can only be ranked by their physical
            // position (ctid). That is not necessarily the order PostgreSQL returned before: it can depend on
            // the query plan, and updates or VACUUM FULL move rows. So this backfill is best effort, not a
            // guarantee that current results stay the same. Ladders last scanned by an older version can remain
            // in the wrong order until the next scan, which saves every ladder again with its Audible order.
            // New ladders get that order directly.
            migrationBuilder.Sql(
                """
                UPDATE "CategoryCategoryLadder" AS target
                SET "Position" = ranked."Position"
                FROM (
                    SELECT ctid AS "__ctid",
                           ROW_NUMBER() OVER (
                               PARTITION BY "_categoryLaddersCategoryLadderId"
                               ORDER BY ctid) - 1 AS "Position"
                    FROM "CategoryCategoryLadder"
                ) AS ranked
                WHERE target.ctid = ranked."__ctid";
                """);

            // Older versions added the same ladder again on every scan: the stored row order did not match the
            // Audible order, so the ladder was not recognised. Merge ladders that hold the same categories in
            // the same stored order onto the oldest ladder id, so no book loses its ladder, then delete the
            // duplicate and unused ladders and the categories that no remaining ladder uses. A rescan is still
            // needed to give old ladders their Audible order.
            // Categories are only referenced by CategoryCategoryLadder (BookCategory points at ladders), so a
            // category without a link row is unused. Leaving it behind would make the next scan insert it again:
            // CategoryImporter builds its category cache from the ladders only.
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE "__CategoryLadderCanonical" (
                    "LadderId" integer NOT NULL PRIMARY KEY,
                    "CanonicalId" integer NOT NULL);

                INSERT INTO "__CategoryLadderCanonical" ("LadderId", "CanonicalId")
                SELECT "LadderId", MIN("LadderId") OVER (PARTITION BY "LadderSignature")
                FROM (
                    SELECT cl."CategoryLadderId" AS "LadderId",
                           COALESCE((
                               SELECT string_agg(link."_categoriesCategoryId"::text, ',' ORDER BY link."Position", link."_categoriesCategoryId")
                               FROM "CategoryCategoryLadder" AS link
                               WHERE link."_categoryLaddersCategoryLadderId" = cl."CategoryLadderId"), '') AS "LadderSignature"
                    FROM "CategoryLadders" AS cl
                ) AS signatures;

                INSERT INTO "BookCategory" ("BookId", "CategoryLadderId")
                SELECT bc."BookId", canonical."CanonicalId"
                FROM "BookCategory" AS bc
                JOIN "__CategoryLadderCanonical" AS canonical ON canonical."LadderId" = bc."CategoryLadderId"
                WHERE canonical."CanonicalId" <> canonical."LadderId"
                ON CONFLICT ("BookId", "CategoryLadderId") DO NOTHING;

                DELETE FROM "BookCategory"
                WHERE "CategoryLadderId" IN (
                    SELECT "LadderId" FROM "__CategoryLadderCanonical" WHERE "CanonicalId" <> "LadderId");

                DELETE FROM "CategoryCategoryLadder"
                WHERE "_categoryLaddersCategoryLadderId" IN (
                    SELECT "LadderId" FROM "__CategoryLadderCanonical" WHERE "CanonicalId" <> "LadderId");

                DELETE FROM "CategoryLadders"
                WHERE "CategoryLadderId" IN (
                    SELECT "LadderId" FROM "__CategoryLadderCanonical" WHERE "CanonicalId" <> "LadderId");

                DELETE FROM "CategoryCategoryLadder"
                WHERE NOT EXISTS (
                    SELECT 1 FROM "BookCategory" AS bc
                    WHERE bc."CategoryLadderId" = "CategoryCategoryLadder"."_categoryLaddersCategoryLadderId");

                DELETE FROM "CategoryLadders"
                WHERE NOT EXISTS (
                    SELECT 1 FROM "BookCategory" AS bc
                    WHERE bc."CategoryLadderId" = "CategoryLadders"."CategoryLadderId");

                DELETE FROM "Categories"
                WHERE NOT EXISTS (
                    SELECT 1 FROM "CategoryCategoryLadder" AS link
                    WHERE link."_categoriesCategoryId" = "Categories"."CategoryId");

                DROP TABLE "__CategoryLadderCanonical";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The duplicate and orphan ladders and the unused categories deleted in Up cannot be restored. Books
            // still point to a ladder with the same categories in the same order, and a scan recreates any
            // ladder or category that has changed.
            migrationBuilder.DropColumn(
                name: "Position",
                table: "CategoryCategoryLadder");
        }
    }
}