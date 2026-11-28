using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VendorAdjustmentEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FinancePayableEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    PayableId = table.Column<string>(type: "TEXT", nullable: false),
                    SupplierInvoiceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", nullable: false),
                    OriginalOpenMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    RemainingMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    EvidenceReference = table.Column<string>(type: "TEXT", nullable: false),
                    SourceVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancePayableEvidence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinancePayableEvidence_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CreditNoteReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    MemoId = table.Column<string>(type: "TEXT", nullable: false),
                    PayableEvidenceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AppliedMinor = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditNoteReferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CreditNoteReferences_FinancePayableEvidence_PayableEvidenceId",
                        column: x => x.PayableEvidenceId,
                        principalTable: "FinancePayableEvidence",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VendorAdjustments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    MemoId = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    ApprovalReference = table.Column<string>(type: "TEXT", nullable: false),
                    SourceCaseId = table.Column<string>(type: "TEXT", nullable: false),
                    PayableEvidenceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AmountMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VendorAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VendorAdjustments_FinancePayableEvidence_PayableEvidenceId",
                        column: x => x.PayableEvidenceId,
                        principalTable: "FinancePayableEvidence",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNoteReferences_LegalEntityId_MemoId",
                table: "CreditNoteReferences",
                columns: new[] { "LegalEntityId", "MemoId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditNoteReferences_PayableEvidenceId",
                table: "CreditNoteReferences",
                column: "PayableEvidenceId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePayableEvidence_LegalEntityId_PayableId",
                table: "FinancePayableEvidence",
                columns: new[] { "LegalEntityId", "PayableId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancePayableEvidence_SupplierInvoiceId",
                table: "FinancePayableEvidence",
                column: "SupplierInvoiceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VendorAdjustments_LegalEntityId_MemoId_Status",
                table: "VendorAdjustments",
                columns: new[] { "LegalEntityId", "MemoId", "Status" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VendorAdjustments_PayableEvidenceId",
                table: "VendorAdjustments",
                column: "PayableEvidenceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CreditNoteReferences");

            migrationBuilder.DropTable(
                name: "VendorAdjustments");

            migrationBuilder.DropTable(
                name: "FinancePayableEvidence");
        }
    }
}
