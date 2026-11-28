using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Procurement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalPolicySnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ApprovalPolicyId",
                table: "RequestRevisions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovalPolicyVersion",
                table: "RequestRevisions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "DemandAmountMinor",
                table: "RequestRevisions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "RequiredApprovalRole",
                table: "RequestRevisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "DemandReference",
                table: "PurchaseRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SplitReason",
                table: "PurchaseRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LegalEntityId = table.Column<string>(type: "TEXT", nullable: false),
                    CostCenter = table.Column<string>(type: "TEXT", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", nullable: false),
                    PolicyVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    RequireDemandReference = table.Column<bool>(type: "INTEGER", nullable: false),
                    BandsJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalPolicies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestRevisions_ApprovalPolicyId",
                table: "RequestRevisions",
                column: "ApprovalPolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalPolicies_LegalEntityId_CostCenter_Currency_PolicyVersion",
                table: "ApprovalPolicies",
                columns: new[] { "LegalEntityId", "CostCenter", "Currency", "PolicyVersion" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_RequestRevisions_ApprovalPolicies_ApprovalPolicyId",
                table: "RequestRevisions",
                column: "ApprovalPolicyId",
                principalTable: "ApprovalPolicies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RequestRevisions_ApprovalPolicies_ApprovalPolicyId",
                table: "RequestRevisions");

            migrationBuilder.DropTable(
                name: "ApprovalPolicies");

            migrationBuilder.DropIndex(
                name: "IX_RequestRevisions_ApprovalPolicyId",
                table: "RequestRevisions");

            migrationBuilder.DropColumn(
                name: "ApprovalPolicyId",
                table: "RequestRevisions");

            migrationBuilder.DropColumn(
                name: "ApprovalPolicyVersion",
                table: "RequestRevisions");

            migrationBuilder.DropColumn(
                name: "DemandAmountMinor",
                table: "RequestRevisions");

            migrationBuilder.DropColumn(
                name: "RequiredApprovalRole",
                table: "RequestRevisions");

            migrationBuilder.DropColumn(
                name: "DemandReference",
                table: "PurchaseRequests");

            migrationBuilder.DropColumn(
                name: "SplitReason",
                table: "PurchaseRequests");
        }
    }
}
