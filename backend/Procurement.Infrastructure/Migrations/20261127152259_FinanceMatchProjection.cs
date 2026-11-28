using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FinanceMatchProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceGrnLineId",
                table: "ReceiptLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FinanceMatchProjections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    MatchId = table.Column<string>(type: "TEXT", nullable: false),
                    MatchVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    SupplierInvoiceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceMatchProjections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceMatchProjections_SupplierInvoices_SupplierInvoiceId",
                        column: x => x.SupplierInvoiceId,
                        principalTable: "SupplierInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceMatchProjections_LegalEntityId_MatchId_MatchVersion",
                table: "FinanceMatchProjections",
                columns: new[] { "LegalEntityId", "MatchId", "MatchVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceMatchProjections_SupplierInvoiceId",
                table: "FinanceMatchProjections",
                column: "SupplierInvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FinanceMatchProjections");

            migrationBuilder.DropColumn(
                name: "SourceGrnLineId",
                table: "ReceiptLines");
        }
    }
}
