using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EShop.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218202023_ModuleSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "settings",
            schema: "stores",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SectionKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                ScopeKey = table.Column<Guid>(type: "TEXT", nullable: true),
                payload = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                Version = table.Column<uint>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_settings", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_settings_section_scope",
            schema: "stores",
            table: "settings",
            columns: new[] { "SectionKey", "ScopeKey" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "settings",
            schema: "stores");
    }
}
