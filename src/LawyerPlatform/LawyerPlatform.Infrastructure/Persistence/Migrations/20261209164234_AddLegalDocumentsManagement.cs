using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLegalDocumentsManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LegalDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    LastVersionNumber = table.Column<int>(type: "int", nullable: false),
                    CurrentPublishedVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalDocuments", x => x.Id);
                    table.CheckConstraint("CK_LegalDocuments_Counters", "[LastVersionNumber] >= 0 AND [Revision] >= 0");
                    table.CheckConstraint("CK_LegalDocuments_DocumentType", "[DocumentType] IN (1, 2, 3, 4)");
                });

            migrationBuilder.CreateTable(
                name: "LegalDocumentVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegalDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    SourceVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TitleAr = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    TitleEn = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ContentAr = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentEn = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangeSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EndedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PublishedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectiveFromUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectiveToUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndReason = table.Column<int>(type: "int", nullable: true),
                    DeactivationReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    DeletedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RestoredOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalDocumentVersions", x => x.Id);
                    table.UniqueConstraint("AK_LegalDocumentVersions_LegalDocumentId_Id", x => new { x.LegalDocumentId, x.Id });
                    table.CheckConstraint("CK_LegalDocumentVersions_Deletion", "[RestoredOnUtc] IS NULL AND\n    (([IsDeleted] = 0 AND [DeletedOnUtc] IS NULL AND [DeletedByUserId] IS NULL)\n    OR ([IsDeleted] = 1 AND [PublishedOnUtc] IS NULL AND [DeletedOnUtc] IS NOT NULL AND [DeletedByUserId] IS NOT NULL))");
                    table.CheckConstraint("CK_LegalDocumentVersions_End", "([EffectiveToUtc] IS NULL AND [EndedByUserId] IS NULL AND [EndReason] IS NULL AND [DeactivationReason] IS NULL)\nOR ([EffectiveToUtc] IS NOT NULL AND [EffectiveFromUtc] IS NOT NULL AND [EffectiveToUtc] >= [EffectiveFromUtc]\n    AND [EndedByUserId] IS NOT NULL AND [EndReason] IS NOT NULL\n    AND (([EndReason] = 1 AND [DeactivationReason] IS NULL)\n      OR ([EndReason] = 2 AND [DeactivationReason] IS NOT NULL AND TRIM([DeactivationReason]) <> '')))");
                    table.CheckConstraint("CK_LegalDocumentVersions_Publication", "([PublishedOnUtc] IS NULL AND [PublishedByUserId] IS NULL AND [EffectiveFromUtc] IS NULL\n    AND [EffectiveToUtc] IS NULL)\nOR ([PublishedOnUtc] IS NOT NULL AND [PublishedByUserId] IS NOT NULL AND [EffectiveFromUtc] IS NOT NULL\n    AND [EffectiveFromUtc] = [PublishedOnUtc])");
                    table.CheckConstraint("CK_LegalDocumentVersions_VersionNumber", "[VersionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_LegalDocumentVersions_LegalDocuments_LegalDocumentId",
                        column: x => x.LegalDocumentId,
                        principalTable: "LegalDocuments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LegalDocumentVersions_SourceVersion",
                        columns: x => new { x.LegalDocumentId, x.SourceVersionId },
                        principalTable: "LegalDocumentVersions",
                        principalColumns: ["LegalDocumentId", "Id"]);
                });

            migrationBuilder.InsertData(
                table: "LegalDocuments",
                columns: ["Id", "CreatedOnUtc", "CurrentPublishedVersionId", "DocumentType", "LastVersionNumber", "ModifiedOnUtc", "Revision"],
                values: new object[,]
                {
                    { new Guid("a1000000-0000-4000-8000-000000000001"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, 1, 0, null, 0L },
                    { new Guid("a1000000-0000-4000-8000-000000000002"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, 2, 0, null, 0L },
                    { new Guid("a1000000-0000-4000-8000-000000000003"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, 3, 0, null, 0L },
                    { new Guid("a1000000-0000-4000-8000-000000000004"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, 4, 0, null, 0L }
                });

            migrationBuilder.CreateIndex(
                name: "IX_LegalDocuments_Id_CurrentPublishedVersionId",
                table: "LegalDocuments",
                columns: ["Id", "CurrentPublishedVersionId"]);

            migrationBuilder.CreateIndex(
                name: "UX_LegalDocuments_DocumentType",
                table: "LegalDocuments",
                column: "DocumentType",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LegalDocumentVersions_LegalDocumentId_SourceVersionId",
                table: "LegalDocumentVersions",
                columns: ["LegalDocumentId", "SourceVersionId"]);

            migrationBuilder.CreateIndex(
                name: "UX_LegalDocumentVersions_ActiveDraft",
                table: "LegalDocumentVersions",
                column: "LegalDocumentId",
                unique: true,
                filter: "[IsDeleted] = 0 AND [PublishedOnUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_LegalDocumentVersions_DocumentId_VersionNumber",
                table: "LegalDocumentVersions",
                columns: ["LegalDocumentId", "VersionNumber"],
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_LegalDocuments_CurrentPublishedVersion",
                table: "LegalDocuments",
                columns: ["Id", "CurrentPublishedVersionId"],
                principalTable: "LegalDocumentVersions",
                principalColumns: ["LegalDocumentId", "Id"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LegalDocuments_CurrentPublishedVersion",
                table: "LegalDocuments");

            migrationBuilder.DropTable(
                name: "LegalDocumentVersions");

            migrationBuilder.DropTable(
                name: "LegalDocuments");
        }
    }
}
