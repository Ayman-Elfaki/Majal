using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EShop.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MoreHotelPatterns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "Orders",
                type: "TEXT",
                maxLength: 9,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            // Enums are stored as their member names now. Changing the column's type keeps the numbers ("0", "1"),
            // which would no longer read as an OrderStatus, so turn them into names.
            migrationBuilder.Sql(
                """
                UPDATE "Orders" SET "Status" = CASE CAST("Status" AS TEXT)
                    WHEN '0' THEN 'Placed'
                    WHEN '1' THEN 'Paid'
                    WHEN '2' THEN 'Shipped'
                    WHEN '3' THEN 'Delivered'
                    WHEN '4' THEN 'Canceled'
                    ELSE "Status"
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "Orders" SET "Status" = CASE "Status"
                    WHEN 'Placed' THEN '0'
                    WHEN 'Paid' THEN '1'
                    WHEN 'Shipped' THEN '2'
                    WHEN 'Delivered' THEN '3'
                    WHEN 'Canceled' THEN '4'
                    ELSE "Status"
                END;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "Orders",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 9);
        }
    }
}
