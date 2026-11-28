using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImportCorrectionChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CorrectionOfBatchId",
                table: "ImportBatches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrectionReason",
                table: "ImportBatches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatches_CorrectionOfBatchId",
                table: "ImportBatches",
                column: "CorrectionOfBatchId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ImportBatches_ImportBatches_CorrectionOfBatchId",
                table: "ImportBatches",
                column: "CorrectionOfBatchId",
                principalTable: "ImportBatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ImportBatches_ImportBatches_CorrectionOfBatchId",
                table: "ImportBatches");

            migrationBuilder.DropIndex(
                name: "IX_ImportBatches_CorrectionOfBatchId",
                table: "ImportBatches");

            migrationBuilder.DropColumn(
                name: "CorrectionOfBatchId",
                table: "ImportBatches");

            migrationBuilder.DropColumn(
                name: "CorrectionReason",
                table: "ImportBatches");
        }
    }
}
