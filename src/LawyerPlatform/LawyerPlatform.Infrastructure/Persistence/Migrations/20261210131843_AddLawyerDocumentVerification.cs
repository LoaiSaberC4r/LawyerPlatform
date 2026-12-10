using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLawyerDocumentVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "LawyerDocuments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                table: "LawyerDocuments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedOnUtc",
                table: "LawyerDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VerificationStatus",
                table: "LawyerDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("""
                EXEC(N'
                    UPDATE documents
                    SET VerificationStatus = CASE WHEN profiles.ApprovalStatus IN (4, 6) THEN 4 ELSE 1 END
                    FROM dbo.LawyerDocuments AS documents
                    INNER JOIN dbo.LawyerProfiles AS profiles ON profiles.Id = documents.LawyerProfileId;
                ');
                """);

            migrationBuilder.AlterColumn<int>(
                name: "VerificationStatus",
                table: "LawyerDocuments",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "LawyerDocumentVerificationHistories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LawyerDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: false),
                    NewStatus = table.Column<int>(type: "int", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LawyerDocumentVerificationHistories", x => x.Id);
                    table.CheckConstraint("CK_LawyerDocumentVerificationHistories_Transition", "[PreviousStatus] IN (1, 4) AND\n(([NewStatus] = 2 AND [RejectionReason] IS NULL)\n    OR ([NewStatus] = 3 AND [RejectionReason] IS NOT NULL AND DATALENGTH(TRIM(NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133) + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288) FROM [RejectionReason] COLLATE Latin1_General_100_BIN2)) > 0))");
                    table.ForeignKey(
                        name: "FK_LawyerDocumentVerificationHistories_LawyerDocuments_LawyerDocumentId",
                        column: x => x.LawyerDocumentId,
                        principalTable: "LawyerDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LawyerDocumentVerificationHistories_UserAccounts_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LawyerDocuments_ReviewedByUserId",
                table: "LawyerDocuments",
                column: "ReviewedByUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LawyerDocuments_Verification",
                table: "LawyerDocuments",
                sql: "([VerificationStatus] IN (1, 4) AND [ReviewedByUserId] IS NULL AND [ReviewedOnUtc] IS NULL AND [RejectionReason] IS NULL)\r\nOR ([VerificationStatus] = 2 AND [ReviewedByUserId] IS NOT NULL AND [ReviewedOnUtc] IS NOT NULL AND [RejectionReason] IS NULL)\r\nOR ([VerificationStatus] = 3 AND [ReviewedByUserId] IS NOT NULL AND [ReviewedOnUtc] IS NOT NULL\r\n    AND [RejectionReason] IS NOT NULL AND DATALENGTH(TRIM(NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) + NCHAR(133) + NCHAR(160) + NCHAR(5760) + NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) + NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) + NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288) FROM [RejectionReason] COLLATE Latin1_General_100_BIN2)) > 0)");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerDocumentVerificationHistories_ReviewedByUserId",
                table: "LawyerDocumentVerificationHistories",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_LawyerDocumentVerificationHistories_DocumentId",
                table: "LawyerDocumentVerificationHistories",
                column: "LawyerDocumentId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_LawyerDocuments_UserAccounts_ReviewedByUserId",
                table: "LawyerDocuments",
                column: "ReviewedByUserId",
                principalTable: "UserAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LawyerDocuments_UserAccounts_ReviewedByUserId",
                table: "LawyerDocuments");

            migrationBuilder.DropTable(
                name: "LawyerDocumentVerificationHistories");

            migrationBuilder.DropIndex(
                name: "IX_LawyerDocuments_ReviewedByUserId",
                table: "LawyerDocuments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LawyerDocuments_Verification",
                table: "LawyerDocuments");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "LawyerDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "LawyerDocuments");

            migrationBuilder.DropColumn(
                name: "ReviewedOnUtc",
                table: "LawyerDocuments");

            migrationBuilder.DropColumn(
                name: "VerificationStatus",
                table: "LawyerDocuments");
        }
    }
}
