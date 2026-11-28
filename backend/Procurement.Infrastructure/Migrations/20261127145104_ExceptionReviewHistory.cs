using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExceptionReviewHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClosureRequestedBy",
                table: "ExceptionCases",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAtUtc",
                table: "ExceptionCases",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerifiedOutcomeReference",
                table: "ExceptionCases",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExceptionActivities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExceptionCaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Actor = table.Column<string>(type: "TEXT", nullable: false),
                    Action = table.Column<string>(type: "TEXT", nullable: false),
                    Evidence = table.Column<string>(type: "TEXT", nullable: false),
                    OutcomeReference = table.Column<string>(type: "TEXT", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExceptionActivities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExceptionActivities_ExceptionCases_ExceptionCaseId",
                        column: x => x.ExceptionCaseId,
                        principalTable: "ExceptionCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionActivities_ExceptionCaseId",
                table: "ExceptionActivities",
                column: "ExceptionCaseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExceptionActivities");

            migrationBuilder.DropColumn(
                name: "ClosureRequestedBy",
                table: "ExceptionCases");

            migrationBuilder.DropColumn(
                name: "DueAtUtc",
                table: "ExceptionCases");

            migrationBuilder.DropColumn(
                name: "VerifiedOutcomeReference",
                table: "ExceptionCases");
        }
    }
}
