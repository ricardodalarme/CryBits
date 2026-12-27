using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261227175625_CharacterFloor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Floor",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Floor",
            table: "characters");
    }
}
