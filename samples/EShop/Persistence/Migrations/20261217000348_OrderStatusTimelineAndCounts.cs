using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EShop.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderStatusTimelineAndCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "Orders",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Timeline",
                table: "Orders",
                type: "TEXT",
                nullable: false,
                // Existing orders get an empty timeline: "" is not valid JSON and would fail to load.
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "OrdersPlaced",
                table: "Customers",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Status",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Timeline",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "OrdersPlaced",
                table: "Customers");
        }
    }
}
