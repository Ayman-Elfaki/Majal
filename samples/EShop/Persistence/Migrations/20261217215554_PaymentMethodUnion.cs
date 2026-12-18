using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EShop.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261217215554_PaymentMethodUnion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PaymentMethod");

        // JSON null, so orders placed before this migration read back with no payment method
        // instead of failing to deserialize an empty string.
        migrationBuilder.AddColumn<string>(
            name: "Payment",
            table: "Orders",
            type: "TEXT",
            nullable: false,
            defaultValue: "null");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Payment",
            table: "Orders");

        migrationBuilder.CreateTable(
            name: "PaymentMethod",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Method = table.Column<string>(type: "TEXT", maxLength: 13, nullable: false),
                OrderId = table.Column<Guid>(type: "TEXT", nullable: true),
                CardholderName = table.Column<string>(type: "TEXT", nullable: true),
                Last4Digits = table.Column<string>(type: "TEXT", nullable: true),
                PayerEmail = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentMethod", x => x.Id);
                table.ForeignKey(
                    name: "FK_PaymentMethod_Orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PaymentMethod_OrderId",
            table: "PaymentMethod",
            column: "OrderId",
            unique: true);
    }
}
