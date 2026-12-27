using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataLayer.Postgres.Migrations;

/// <inheritdoc />
public partial class AddIsWishList : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsWishList",
            table: "LibraryBooks",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsWishList",
            table: "LibraryBooks");
    }
}
