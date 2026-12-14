using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountHardDeleteFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FileCleanupJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NextAttemptOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAttemptOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseExpiresOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ProcessingToken = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CompletedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileCleanupJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegalAgreementSubjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalAgreementSubjects", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LegalDocumentVersions_EndedByUserId",
                table: "LegalDocumentVersions",
                column: "EndedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LegalDocumentVersions_PublishedByUserId",
                table: "LegalDocumentVersions",
                column: "PublishedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerProfiles_ProfileImageStorageKey",
                table: "LawyerProfiles",
                column: "ProfileImageStorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerDocuments_StorageKey",
                table: "LawyerDocuments",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerProfiles_ApprovedByUserId",
                table: "LawyerProfiles",
                column: "ApprovedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerApprovalStatusHistory_ChangedByUserId",
                table: "LawyerApprovalStatusHistory",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_AggregateId_Status",
                table: "EmailOutboxMessages",
                columns: ["AggregateId", "Status"]);

            migrationBuilder.CreateIndex(
                name: "IX_FileCleanupJobs_EntityId_StorageKey",
                table: "FileCleanupJobs",
                columns: ["EntityId", "StorageKey"],
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FileCleanupJobs_Status_CreatedOnUtc",
                table: "FileCleanupJobs",
                columns: ["Status", "CreatedOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "IX_FileCleanupJobs_Status_LeaseExpiresOnUtc",
                table: "FileCleanupJobs",
                columns: ["Status", "LeaseExpiresOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "IX_FileCleanupJobs_Status_NextAttemptOnUtc",
                table: "FileCleanupJobs",
                columns: ["Status", "NextAttemptOnUtc"]);

            // Keep the original FK until all legacy owners have a subject. No evidence row is rewritten.
            migrationBuilder.Sql("""
                INSERT INTO [LegalAgreementSubjects] ([Id])
                SELECT [Id] FROM [UserAccounts] WITH (TABLOCKX, HOLDLOCK);
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_LegalAgreementAcceptances_LegalAgreementSubjects_UserAccountId",
                table: "LegalAgreementAcceptances",
                column: "UserAccountId",
                principalTable: "LegalAgreementSubjects",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_UserAccounts_LegalAgreementSubjects_Id",
                table: "UserAccounts",
                column: "Id",
                principalTable: "LegalAgreementSubjects",
                principalColumn: "Id");

            migrationBuilder.DropForeignKey(
                name: "FK_LegalAgreementAcceptances_UserAccounts_UserAccountId",
                table: "LegalAgreementAcceptances");

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [TR_AdministrativeAuditLogs_AppendOnly] ON [AdministrativeAuditLogs]
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51010, ''Historical records are append-only.'', 1;
                END');
                """);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [TR_LegalAgreementSubjects_AppendOnly] ON [LegalAgreementSubjects]
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51010, ''Historical records are append-only.'', 1;
                END');
                """);
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [TR_LegalAgreementAcceptances_AppendOnly] ON [LegalAgreementAcceptances]
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51010, ''Historical records are append-only.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [FileCleanupJobs])
                    OR EXISTS (SELECT 1 FROM [LegalAgreementSubjects] s
                        WHERE NOT EXISTS (SELECT 1 FROM [UserAccounts] u WHERE u.Id = s.Id))
                    OR EXISTS (SELECT 1 FROM [AdministrativeAuditLogs] WHERE [Action] IN
                        ('Clients.HardDeleted','Lawyers.HardDeleted','Administrators.HardDeleted','AdministrativeRoles.HardDeleted'))
                    THROW 51011, 'Permanent deletion data exists. A reviewed forward migration is required.', 1;
                DROP TRIGGER [TR_AdministrativeAuditLogs_AppendOnly];
                DROP TRIGGER [TR_LegalAgreementSubjects_AppendOnly];
                DROP TRIGGER [TR_LegalAgreementAcceptances_AppendOnly];
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_LegalAgreementAcceptances_LegalAgreementSubjects_UserAccountId",
                table: "LegalAgreementAcceptances");

            migrationBuilder.DropForeignKey(
                name: "FK_UserAccounts_LegalAgreementSubjects_Id",
                table: "UserAccounts");

            migrationBuilder.DropTable(
                name: "FileCleanupJobs");

            migrationBuilder.DropTable(
                name: "LegalAgreementSubjects");

            migrationBuilder.DropIndex(
                name: "IX_LegalDocumentVersions_EndedByUserId",
                table: "LegalDocumentVersions");

            migrationBuilder.DropIndex(
                name: "IX_LegalDocumentVersions_PublishedByUserId",
                table: "LegalDocumentVersions");

            migrationBuilder.DropIndex(
                name: "IX_LawyerProfiles_ProfileImageStorageKey",
                table: "LawyerProfiles");

            migrationBuilder.DropIndex(
                name: "IX_LawyerDocuments_StorageKey",
                table: "LawyerDocuments");

            migrationBuilder.DropIndex(
                name: "IX_LawyerProfiles_ApprovedByUserId",
                table: "LawyerProfiles");

            migrationBuilder.DropIndex(
                name: "IX_LawyerApprovalStatusHistory_ChangedByUserId",
                table: "LawyerApprovalStatusHistory");

            migrationBuilder.DropIndex(
                name: "IX_EmailOutboxMessages_AggregateId_Status",
                table: "EmailOutboxMessages");

            migrationBuilder.AddForeignKey(
                name: "FK_LegalAgreementAcceptances_UserAccounts_UserAccountId",
                table: "LegalAgreementAcceptances",
                column: "UserAccountId",
                principalTable: "UserAccounts",
                principalColumn: "Id");
        }
    }
}
