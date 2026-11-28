using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConnectedReceiptSerials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "IssuedVersion",
                table: "PurchaseOrders",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SerialRequired",
                table: "PurchaseOrderLines",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ReceiptSerials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptLineId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    SkuId = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptSerials", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReceiptSerials_ReceiptLines_ReceiptLineId",
                        column: x => x.ReceiptLineId,
                        principalTable: "ReceiptLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSerials_LegalEntityId_SkuId_Value",
                table: "ReceiptSerials",
                columns: new[] { "LegalEntityId", "SkuId", "Value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSerials_ReceiptLineId",
                table: "ReceiptSerials",
                column: "ReceiptLineId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptSerials");

            migrationBuilder.DropColumn(
                name: "IssuedVersion",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "SerialRequired",
                table: "PurchaseOrderLines");
        }
    }
}
