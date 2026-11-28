using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocalMatchAssessments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MatchCases_SupplierInvoiceId",
                table: "MatchCases");

            migrationBuilder.AddColumn<string>(
                name: "EvidenceReference",
                table: "MatchCases",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "InvoiceVersion",
                table: "MatchCases",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotJson",
                table: "MatchCases",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_MatchCases_SupplierInvoiceId_InvoiceVersion",
                table: "MatchCases",
                columns: new[] { "SupplierInvoiceId", "InvoiceVersion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MatchCases_SupplierInvoiceId_InvoiceVersion",
                table: "MatchCases");

            migrationBuilder.DropColumn(
                name: "EvidenceReference",
                table: "MatchCases");

            migrationBuilder.DropColumn(
                name: "InvoiceVersion",
                table: "MatchCases");

            migrationBuilder.DropColumn(
                name: "SnapshotJson",
                table: "MatchCases");

            migrationBuilder.CreateIndex(
                name: "IX_MatchCases_SupplierInvoiceId",
                table: "MatchCases",
                column: "SupplierInvoiceId");
        }
    }
}
