using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhysicalReturnEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAtUtc",
                table: "SupplierReturns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletedBy",
                table: "SupplierReturns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhysicalEvidenceReference",
                table: "SupplierReturns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedAcceptedQuantity",
                table: "SupplierReturns",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedRejectedQuantity",
                table: "SupplierReturns",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedAcceptedQuantity",
                table: "ReceiptLines",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedRejectedQuantity",
                table: "ReceiptLines",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedAcceptedQuantity",
                table: "PurchaseOrderLines",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletedAtUtc",
                table: "SupplierReturns");

            migrationBuilder.DropColumn(
                name: "CompletedBy",
                table: "SupplierReturns");

            migrationBuilder.DropColumn(
                name: "PhysicalEvidenceReference",
                table: "SupplierReturns");

            migrationBuilder.DropColumn(
                name: "ReturnedAcceptedQuantity",
                table: "SupplierReturns");

            migrationBuilder.DropColumn(
                name: "ReturnedRejectedQuantity",
                table: "SupplierReturns");

            migrationBuilder.DropColumn(
                name: "ReturnedAcceptedQuantity",
                table: "ReceiptLines");

            migrationBuilder.DropColumn(
                name: "ReturnedRejectedQuantity",
                table: "ReceiptLines");

            migrationBuilder.DropColumn(
                name: "ReturnedAcceptedQuantity",
                table: "PurchaseOrderLines");
        }
    }
}
