using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnknownPriceReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnknownPriceReason",
                table: "PurchaseRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PriceExceptionAcceptances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PurchaseRequestId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RequestRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AcceptedBy = table.Column<string>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: false),
                    EvidenceReference = table.Column<string>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceExceptionAcceptances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PriceExceptionAcceptances_PurchaseRequests_PurchaseRequestId",
                        column: x => x.PurchaseRequestId,
                        principalTable: "PurchaseRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PriceExceptionAcceptances_RequestRevisions_RequestRevisionId",
                        column: x => x.RequestRevisionId,
                        principalTable: "RequestRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PriceExceptionAcceptances_PurchaseRequestId",
                table: "PriceExceptionAcceptances",
                column: "PurchaseRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceExceptionAcceptances_RequestRevisionId",
                table: "PriceExceptionAcceptances",
                column: "RequestRevisionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PriceExceptionAcceptances");

            migrationBuilder.DropColumn(
                name: "UnknownPriceReason",
                table: "PurchaseRequests");
        }
    }
}
