using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EShop.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218192216_AllMajalFeatures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_CategoryTranslation_Categories_CategoryId",
            table: "CategoryTranslation");

        migrationBuilder.DropForeignKey(
            name: "FK_OrderLine_Orders_OrderId",
            table: "OrderLine");

        migrationBuilder.DropForeignKey(
            name: "FK_Products_Categories_CategoryId",
            table: "Products");

        migrationBuilder.DropForeignKey(
            name: "FK_ProductTranslation_Products_ProductId",
            table: "ProductTranslation");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Products",
            table: "Products");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Orders",
            table: "Orders");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Customers",
            table: "Customers");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Categories",
            table: "Categories");

        migrationBuilder.DropPrimaryKey(
            name: "PK_ProductTranslation",
            table: "ProductTranslation");

        migrationBuilder.DropPrimaryKey(
            name: "PK_OrderLine",
            table: "OrderLine");

        migrationBuilder.DropPrimaryKey(
            name: "PK_CategoryTranslation",
            table: "CategoryTranslation");

        migrationBuilder.EnsureSchema(
            name: "stores");

        migrationBuilder.EnsureSchema(
            name: "categories");

        migrationBuilder.EnsureSchema(
            name: "customers");

        migrationBuilder.EnsureSchema(
            name: "orders");

        migrationBuilder.EnsureSchema(
            name: "catalog");

        // SQLite treats table names case-insensitively, so hop through a temporary name for case-only renames.
        migrationBuilder.RenameTable(name: "Products", newName: "products_tmp");
        migrationBuilder.RenameTable(name: "products_tmp", newName: "products", newSchema: "catalog");

        migrationBuilder.RenameTable(name: "Orders", newName: "orders_tmp");
        migrationBuilder.RenameTable(name: "orders_tmp", newName: "orders", newSchema: "orders");

        migrationBuilder.RenameTable(name: "Customers", newName: "customers_tmp");
        migrationBuilder.RenameTable(name: "customers_tmp", newName: "customers", newSchema: "customers");

        migrationBuilder.RenameTable(name: "Categories", newName: "categories_tmp");
        migrationBuilder.RenameTable(name: "categories_tmp", newName: "categories", newSchema: "categories");

        migrationBuilder.RenameTable(
            name: "ProductTranslation",
            newName: "product_translations",
            newSchema: "catalog");

        migrationBuilder.RenameTable(
            name: "OrderLine",
            newName: "order_lines",
            newSchema: "orders");

        migrationBuilder.RenameTable(
            name: "CategoryTranslation",
            newName: "category_translations",
            newSchema: "categories");

        migrationBuilder.RenameIndex(
            name: "IX_Products_SortOrder_Id",
            schema: "catalog",
            table: "products",
            newName: "IX_products_SortOrder_Id");

        migrationBuilder.RenameIndex(
            name: "IX_Products_CategoryId",
            schema: "catalog",
            table: "products",
            newName: "IX_products_CategoryId");

        migrationBuilder.RenameIndex(
            name: "IX_Orders_CustomerId",
            schema: "orders",
            table: "orders",
            newName: "IX_orders_CustomerId");

        migrationBuilder.RenameIndex(
            name: "IX_ProductTranslation_ProductId_Locale",
            schema: "catalog",
            table: "product_translations",
            newName: "IX_product_translations_ProductId_Locale");

        migrationBuilder.RenameIndex(
            name: "IX_OrderLine_SortOrder_Id",
            schema: "orders",
            table: "order_lines",
            newName: "IX_order_lines_SortOrder_Id");

        migrationBuilder.RenameIndex(
            name: "IX_OrderLine_OrderId",
            schema: "orders",
            table: "order_lines",
            newName: "IX_order_lines_OrderId");

        migrationBuilder.RenameIndex(
            name: "IX_CategoryTranslation_CategoryId_Locale",
            schema: "categories",
            table: "category_translations",
            newName: "IX_category_translations_CategoryId_Locale");

        migrationBuilder.AddPrimaryKey(
            name: "PK_products",
            schema: "catalog",
            table: "products",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_orders",
            schema: "orders",
            table: "orders",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_customers",
            schema: "customers",
            table: "customers",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_categories",
            schema: "categories",
            table: "categories",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_product_translations",
            schema: "catalog",
            table: "product_translations",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_order_lines",
            schema: "orders",
            table: "order_lines",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_category_translations",
            schema: "categories",
            table: "category_translations",
            column: "Id");

        migrationBuilder.CreateTable(
            name: "announcements",
            schema: "stores",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                StoreId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                Summary = table.Column<string>(type: "TEXT", nullable: true),
                Title = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_announcements", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "stores",
            schema: "stores",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                WebhookSecret = table.Column<string>(type: "TEXT", nullable: true),
                Tier = table.Column<int>(type: "INTEGER", nullable: false),
                Metadata = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stores", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_announcements_StoreId",
            schema: "stores",
            table: "announcements",
            column: "StoreId");

        migrationBuilder.CreateIndex(
            name: "IX_stores_Name",
            schema: "stores",
            table: "stores",
            column: "Name",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_category_translations_categories_CategoryId",
            schema: "categories",
            table: "category_translations",
            column: "CategoryId",
            principalSchema: "categories",
            principalTable: "categories",
            principalColumn: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_order_lines_orders_OrderId",
            schema: "orders",
            table: "order_lines",
            column: "OrderId",
            principalSchema: "orders",
            principalTable: "orders",
            principalColumn: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_product_translations_products_ProductId",
            schema: "catalog",
            table: "product_translations",
            column: "ProductId",
            principalSchema: "catalog",
            principalTable: "products",
            principalColumn: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_products_categories_CategoryId",
            schema: "catalog",
            table: "products",
            column: "CategoryId",
            principalSchema: "categories",
            principalTable: "categories",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_category_translations_categories_CategoryId",
            schema: "categories",
            table: "category_translations");

        migrationBuilder.DropForeignKey(
            name: "FK_order_lines_orders_OrderId",
            schema: "orders",
            table: "order_lines");

        migrationBuilder.DropForeignKey(
            name: "FK_product_translations_products_ProductId",
            schema: "catalog",
            table: "product_translations");

        migrationBuilder.DropForeignKey(
            name: "FK_products_categories_CategoryId",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropTable(
            name: "announcements",
            schema: "stores");

        migrationBuilder.DropTable(
            name: "stores",
            schema: "stores");

        migrationBuilder.DropPrimaryKey(
            name: "PK_products",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropPrimaryKey(
            name: "PK_orders",
            schema: "orders",
            table: "orders");

        migrationBuilder.DropPrimaryKey(
            name: "PK_customers",
            schema: "customers",
            table: "customers");

        migrationBuilder.DropPrimaryKey(
            name: "PK_categories",
            schema: "categories",
            table: "categories");

        migrationBuilder.DropPrimaryKey(
            name: "PK_product_translations",
            schema: "catalog",
            table: "product_translations");

        migrationBuilder.DropPrimaryKey(
            name: "PK_order_lines",
            schema: "orders",
            table: "order_lines");

        migrationBuilder.DropPrimaryKey(
            name: "PK_category_translations",
            schema: "categories",
            table: "category_translations");

        // SQLite treats table names case-insensitively, so hop through a temporary name for case-only renames.
        migrationBuilder.RenameTable(name: "products", schema: "catalog", newName: "products_tmp");
        migrationBuilder.RenameTable(name: "products_tmp", newName: "Products");

        migrationBuilder.RenameTable(name: "orders", schema: "orders", newName: "orders_tmp");
        migrationBuilder.RenameTable(name: "orders_tmp", newName: "Orders");

        migrationBuilder.RenameTable(name: "customers", schema: "customers", newName: "customers_tmp");
        migrationBuilder.RenameTable(name: "customers_tmp", newName: "Customers");

        migrationBuilder.RenameTable(name: "categories", schema: "categories", newName: "categories_tmp");
        migrationBuilder.RenameTable(name: "categories_tmp", newName: "Categories");

        migrationBuilder.RenameTable(
            name: "product_translations",
            schema: "catalog",
            newName: "ProductTranslation");

        migrationBuilder.RenameTable(
            name: "order_lines",
            schema: "orders",
            newName: "OrderLine");

        migrationBuilder.RenameTable(
            name: "category_translations",
            schema: "categories",
            newName: "CategoryTranslation");

        migrationBuilder.RenameIndex(
            name: "IX_products_SortOrder_Id",
            table: "Products",
            newName: "IX_Products_SortOrder_Id");

        migrationBuilder.RenameIndex(
            name: "IX_products_CategoryId",
            table: "Products",
            newName: "IX_Products_CategoryId");

        migrationBuilder.RenameIndex(
            name: "IX_orders_CustomerId",
            table: "Orders",
            newName: "IX_Orders_CustomerId");

        migrationBuilder.RenameIndex(
            name: "IX_product_translations_ProductId_Locale",
            table: "ProductTranslation",
            newName: "IX_ProductTranslation_ProductId_Locale");

        migrationBuilder.RenameIndex(
            name: "IX_order_lines_SortOrder_Id",
            table: "OrderLine",
            newName: "IX_OrderLine_SortOrder_Id");

        migrationBuilder.RenameIndex(
            name: "IX_order_lines_OrderId",
            table: "OrderLine",
            newName: "IX_OrderLine_OrderId");

        migrationBuilder.RenameIndex(
            name: "IX_category_translations_CategoryId_Locale",
            table: "CategoryTranslation",
            newName: "IX_CategoryTranslation_CategoryId_Locale");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Products",
            table: "Products",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Orders",
            table: "Orders",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Customers",
            table: "Customers",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Categories",
            table: "Categories",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_ProductTranslation",
            table: "ProductTranslation",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_OrderLine",
            table: "OrderLine",
            column: "Id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_CategoryTranslation",
            table: "CategoryTranslation",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_CategoryTranslation_Categories_CategoryId",
            table: "CategoryTranslation",
            column: "CategoryId",
            principalTable: "Categories",
            principalColumn: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_OrderLine_Orders_OrderId",
            table: "OrderLine",
            column: "OrderId",
            principalTable: "Orders",
            principalColumn: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_Products_Categories_CategoryId",
            table: "Products",
            column: "CategoryId",
            principalTable: "Categories",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ProductTranslation_Products_ProductId",
            table: "ProductTranslation",
            column: "ProductId",
            principalTable: "Products",
            principalColumn: "Id");
    }
}
