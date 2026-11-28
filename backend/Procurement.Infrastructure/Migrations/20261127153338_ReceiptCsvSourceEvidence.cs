using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptCsvSourceEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrderLines_PurchaseOrderId",
                table: "PurchaseOrderLines");

            migrationBuilder.AddColumn<string>(
                name: "SourceLineCode",
                table: "PurchaseOrderLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalSource",
                table: "ImportBatches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLines_PurchaseOrderId_SourceLineCode",
                table: "PurchaseOrderLines",
                columns: new[] { "PurchaseOrderId", "SourceLineCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrderLines_PurchaseOrderId_SourceLineCode",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "SourceLineCode",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "OriginalSource",
                table: "ImportBatches");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLines_PurchaseOrderId",
                table: "PurchaseOrderLines",
                column: "PurchaseOrderId");
        }
    }
}
