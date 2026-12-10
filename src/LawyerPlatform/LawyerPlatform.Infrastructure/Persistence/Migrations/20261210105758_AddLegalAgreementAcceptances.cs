using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLegalAgreementAcceptances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LegalAgreementAcceptances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ConsultationRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LegalDocumentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorType = table.Column<int>(type: "int", nullable: false),
                    AcceptanceSource = table.Column<int>(type: "int", nullable: false),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    AcceptedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalAgreementAcceptances", x => x.Id);
                    table.CheckConstraint("CK_LegalAgreementAcceptances_Correlation", "[CorrelationId] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Za-z._-]%' AND DATALENGTH([CorrelationId]) BETWEEN 2 AND 256 AND LEN([CorrelationId]) * 2 = DATALENGTH([CorrelationId])");
                    table.CheckConstraint("CK_LegalAgreementAcceptances_Guids", "[Id] <> '00000000-0000-0000-0000-000000000000'\nAND [LegalDocumentVersionId] <> '00000000-0000-0000-0000-000000000000'\nAND ([UserAccountId] IS NULL OR [UserAccountId] <> '00000000-0000-0000-0000-000000000000')\nAND ([ConsultationRequestId] IS NULL OR [ConsultationRequestId] <> '00000000-0000-0000-0000-000000000000')");
                    table.CheckConstraint("CK_LegalAgreementAcceptances_Language", "DATALENGTH([Language]) = 2 AND [Language] COLLATE Latin1_General_100_BIN2 IN ('ar', 'en')");
                    table.CheckConstraint("CK_LegalAgreementAcceptances_Owner", "([UserAccountId] IS NOT NULL AND [ConsultationRequestId] IS NULL\n    AND [ActorType] IN (2, 3) AND [AcceptanceSource] IN (1, 3))\nOR ([UserAccountId] IS NULL AND [ConsultationRequestId] IS NOT NULL\n    AND [ActorType] = 1 AND [AcceptanceSource] = 2)");
                    table.ForeignKey(
                        name: "FK_LegalAgreementAcceptances_ConsultationRequests_ConsultationRequestId",
                        column: x => x.ConsultationRequestId,
                        principalTable: "ConsultationRequests",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LegalAgreementAcceptances_LegalDocumentVersions_LegalDocumentVersionId",
                        column: x => x.LegalDocumentVersionId,
                        principalTable: "LegalDocumentVersions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LegalAgreementAcceptances_UserAccounts_UserAccountId",
                        column: x => x.UserAccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LegalAgreementAcceptances_LegalDocumentVersionId",
                table: "LegalAgreementAcceptances",
                column: "LegalDocumentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_LegalAgreementAcceptances_User_History",
                table: "LegalAgreementAcceptances",
                columns: ["UserAccountId", "AcceptedOnUtc", "Id"],
                descending: [false, true, true]);

            migrationBuilder.CreateIndex(
                name: "UX_LegalAgreementAcceptances_GuestRequest_Version",
                table: "LegalAgreementAcceptances",
                columns: ["ConsultationRequestId", "LegalDocumentVersionId"],
                unique: true,
                filter: "[ConsultationRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_LegalAgreementAcceptances_User_Version",
                table: "LegalAgreementAcceptances",
                columns: ["UserAccountId", "LegalDocumentVersionId"],
                unique: true,
                filter: "[UserAccountId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LegalAgreementAcceptances");
        }
    }
}
