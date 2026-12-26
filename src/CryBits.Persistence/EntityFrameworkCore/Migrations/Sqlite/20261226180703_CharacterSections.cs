using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261226180703_CharacterSections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Old character documents are not converted. Their rows are set aside, not destroyed, so the server
        // starts with no unreadable character and every name is free again.
        migrationBuilder.Sql("CREATE TABLE characters_before_sections AS SELECT * FROM characters;");
        migrationBuilder.Sql("DELETE FROM characters;");

        migrationBuilder.DropCheckConstraint(
            name: "ck_characters_state_schema_version",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "StateJson",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "StateSchemaVersion",
            table: "characters");

        migrationBuilder.AddColumn<string>(
            name: "Facing",
            table: "characters",
            type: "TEXT",
            maxLength: 16,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "GoodsJson",
            table: "characters",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "Level",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "MapId",
            table: "characters",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<long>(
            name: "PlayedTicks",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "SectionsJson",
            table: "characters",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "WorldX",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "ZoneId",
            table: "characters",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<int>(
            name: "WorldY",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_characters_level",
            table: "characters",
            sql: "\"Level\" >= 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Characters made since have no old document, so they are removed and the set-aside rows return.
        migrationBuilder.Sql("DELETE FROM characters;");

        migrationBuilder.DropCheckConstraint(
            name: "ck_characters_level",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "Facing",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "GoodsJson",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "Level",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "MapId",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "PlayedTicks",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "SectionsJson",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "WorldX",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "ZoneId",
            table: "characters");

        migrationBuilder.DropColumn(
            name: "WorldY",
            table: "characters");

        migrationBuilder.AddColumn<string>(
            name: "StateJson",
            table: "characters",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<int>(
            name: "StateSchemaVersion",
            table: "characters",
            type: "INTEGER",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddCheckConstraint(
            name: "ck_characters_state_schema_version",
            table: "characters",
            sql: "\"StateSchemaVersion\" >= 1");

        const string columns =
            "\"Id\", \"AccountId\", \"NameNormalized\", \"NameDisplay\", \"ClassId\", \"StateJson\", \"StateSchemaVersion\", "
            + "\"ContentRevision\", \"Version\", \"CreatedAt\", \"UpdatedAt\", \"LastSeenAt\"";
        // A set-aside character whose account is gone since stays gone.
        const string owned = "WHERE \"AccountId\" IN (SELECT \"Id\" FROM accounts)";
        // SQLite drops columns by rebuilding the table after this statement, so the new ones still need a value.
        const string leaving =
            "\"Facing\", \"GoodsJson\", \"Level\", \"MapId\", \"PlayedTicks\", \"SectionsJson\", \"WorldX\", \"WorldY\", \"ZoneId\"";
        migrationBuilder.Sql(
            $"INSERT INTO characters ({columns}, {leaving}) "
            + $"SELECT {columns}, 0, '', 1, '', 0, '', 0, 0, '' FROM characters_before_sections {owned};");
        migrationBuilder.Sql("DROP TABLE characters_before_sections;");
    }
}
