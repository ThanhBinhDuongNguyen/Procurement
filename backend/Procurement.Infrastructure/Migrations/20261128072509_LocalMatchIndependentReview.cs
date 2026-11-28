using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocalMatchIndependentReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LocalMatchApprovals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SupplierInvoiceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MatchCaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InvoiceVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    ApprovedBy = table.Column<string>(type: "TEXT", nullable: false),
                    EvidenceReference = table.Column<string>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalMatchApprovals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocalMatchApprovals_MatchCases_MatchCaseId",
                        column: x => x.MatchCaseId,
                        principalTable: "MatchCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LocalMatchApprovals_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocalMatchApprovals_MatchCaseId",
                table: "LocalMatchApprovals",
                column: "MatchCaseId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalMatchApprovals_SupplierInvoiceId",
                table: "LocalMatchApprovals",
                column: "SupplierInvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocalMatchApprovals");
        }
    }
}
