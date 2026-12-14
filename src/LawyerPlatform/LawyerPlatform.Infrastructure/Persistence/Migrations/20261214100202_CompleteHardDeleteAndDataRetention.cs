using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompleteHardDeleteAndDataRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "StorageOwnerId",
                table: "FileCleanupJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailureReviewedOnUtc",
                table: "EmailOutboxMessages",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "ContactInquiries",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.CreateTable(
                name: "EmailOutboxReceipts",
                columns: table => new
                {
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailOutboxReceipts", x => x.KeyHash);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetChallenges_ConsumedOnUtc",
                table: "PasswordResetChallenges",
                column: "ConsumedOnUtc");

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetChallenges_InvalidatedOnUtc",
                table: "PasswordResetChallenges",
                column: "InvalidatedOnUtc");

            migrationBuilder.CreateIndex(
                name: "IX_FileCleanupJobs_Status_CompletedOnUtc_Id",
                table: "FileCleanupJobs",
                columns: ["Status", "CompletedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_Status_ProcessedOnUtc_Id",
                table: "EmailOutboxMessages",
                columns: ["Status", "ProcessedOnUtc", "Id"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [EmailOutboxReceipts])
                    OR EXISTS (SELECT 1 FROM [FileCleanupJobs] WHERE [StorageOwnerId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [EmailOutboxMessages] WHERE [FailureReviewedOnUtc] IS NOT NULL)
                    THROW 51012, 'Retention evidence or document cleanup jobs exist. Use a reviewed forward migration.', 1;
                """);

            migrationBuilder.DropTable(
                name: "EmailOutboxReceipts");

            migrationBuilder.DropIndex(
                name: "IX_PasswordResetChallenges_ConsumedOnUtc",
                table: "PasswordResetChallenges");

            migrationBuilder.DropIndex(
                name: "IX_PasswordResetChallenges_InvalidatedOnUtc",
                table: "PasswordResetChallenges");

            migrationBuilder.DropIndex(
                name: "IX_FileCleanupJobs_Status_CompletedOnUtc_Id",
                table: "FileCleanupJobs");

            migrationBuilder.DropIndex(
                name: "IX_EmailOutboxMessages_Status_ProcessedOnUtc_Id",
                table: "EmailOutboxMessages");

            migrationBuilder.DropColumn(
                name: "StorageOwnerId",
                table: "FileCleanupJobs");

            migrationBuilder.DropColumn(
                name: "FailureReviewedOnUtc",
                table: "EmailOutboxMessages");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ContactInquiries");
        }
    }
}
