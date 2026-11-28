using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SerialDispositionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ReceiptSerials_LegalEntityId_SkuId_Value",
                table: "ReceiptSerials");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "ReceiptSerials",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "SerialDeactivations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptSerialId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SupplierReturnId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ReceiptCorrectionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    EvidenceReference = table.Column<string>(type: "TEXT", nullable: false),
                    RecordedBy = table.Column<string>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SerialDeactivations", x => x.Id);
                    table.CheckConstraint("CK_SerialDeactivation_Reference", "(\"SupplierReturnId\" IS NOT NULL AND \"ReceiptCorrectionId\" IS NULL) OR (\"SupplierReturnId\" IS NULL AND \"ReceiptCorrectionId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SerialDeactivations_ReceiptCorrections_ReceiptCorrectionId",
                        column: x => x.ReceiptCorrectionId,
                        principalTable: "ReceiptCorrections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SerialDeactivations_ReceiptSerials_ReceiptSerialId",
                        column: x => x.ReceiptSerialId,
                        principalTable: "ReceiptSerials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SerialDeactivations_SupplierReturns_SupplierReturnId",
                        column: x => x.SupplierReturnId,
                        principalTable: "SupplierReturns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSerials_LegalEntityId_SkuId_Value",
                table: "ReceiptSerials",
                columns: new[] { "LegalEntityId", "SkuId", "Value" },
                unique: true,
                filter: "\"IsActive\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SerialDeactivations_ReceiptCorrectionId",
                table: "SerialDeactivations",
                column: "ReceiptCorrectionId");

            migrationBuilder.CreateIndex(
                name: "IX_SerialDeactivations_ReceiptSerialId",
                table: "SerialDeactivations",
                column: "ReceiptSerialId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SerialDeactivations_SupplierReturnId",
                table: "SerialDeactivations",
                column: "SupplierReturnId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SerialDeactivations");

            migrationBuilder.DropIndex(
                name: "IX_ReceiptSerials_LegalEntityId_SkuId_Value",
                table: "ReceiptSerials");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "ReceiptSerials");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSerials_LegalEntityId_SkuId_Value",
                table: "ReceiptSerials",
                columns: new[] { "LegalEntityId", "SkuId", "Value" },
                unique: true);
        }
    }
}
