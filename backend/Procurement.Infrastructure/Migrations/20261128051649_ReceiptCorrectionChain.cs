using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptCorrectionChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Superseded",
                table: "ReceiptLines",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ReceiptCorrections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OriginalReceiptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReplacementReceiptId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OrderVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    ProposedBy = table.Column<string>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: false),
                    EvidenceReference = table.Column<string>(type: "TEXT", nullable: false),
                    ReplacementGrnId = table.Column<string>(type: "TEXT", nullable: false),
                    ReplacementQcId = table.Column<string>(type: "TEXT", nullable: false),
                    LinesJson = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    ReviewedBy = table.Column<string>(type: "TEXT", nullable: true),
                    AppliedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptCorrections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReceiptCorrections_Receipts_OriginalReceiptId",
                        column: x => x.OriginalReceiptId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceiptCorrections_Receipts_ReplacementReceiptId",
                        column: x => x.ReplacementReceiptId,
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptCorrections_OriginalReceiptId",
                table: "ReceiptCorrections",
                column: "OriginalReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptCorrections_ReplacementReceiptId",
                table: "ReceiptCorrections",
                column: "ReplacementReceiptId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptCorrections");

            migrationBuilder.DropColumn(
                name: "Superseded",
                table: "ReceiptLines");
        }
    }
}
