using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdministrativeAccessControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PasswordResetChallenges_UserAccountId_CreatedOnUtc",
                table: "PasswordResetChallenges");

            migrationBuilder.DropIndex(
                name: "UX_PasswordResetChallenges_Current_UserAccountId",
                table: "PasswordResetChallenges");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastLoginOnUtc",
                table: "UserAccounts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CredentialVersionAtCreation",
                table: "PasswordResetChallenges",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                table: "PasswordResetChallenges",
                type: "int",
                nullable: false,
                defaultValue: 1);

            // Legacy secrets were not bound to the challenge purpose or credential version.
            // Preserve the rows for history and require a newly issued challenge after deployment.
            migrationBuilder.Sql("""
                UPDATE challenges
                SET [CredentialVersionAtCreation] = accounts.[CredentialVersion],
                    [InvalidatedOnUtc] = CASE
                        WHEN challenges.[ConsumedOnUtc] IS NULL AND challenges.[InvalidatedOnUtc] IS NULL
                        THEN SYSUTCDATETIME() ELSE challenges.[InvalidatedOnUtc] END
                FROM [PasswordResetChallenges] AS challenges
                JOIN [UserAccounts] AS accounts ON accounts.[Id] = challenges.[UserAccountId];
                """);

            migrationBuilder.CreateTable(
                name: "AdministrativeAuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorRole = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EntityId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OldValues = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    NewValues = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministrativeAuditLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdministrativeRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NormalizedNameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NormalizedNameEn = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    DescriptionAr = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministrativeRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdministratorProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministratorProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdministratorProfiles_UserAccounts_UserAccountId",
                        column: x => x.UserAccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Module = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    DescriptionAr = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    DescriptionEn = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdministratorRoles",
                columns: table => new
                {
                    AdministratorProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdministrativeRoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministratorRoles", x => new { x.AdministratorProfileId, x.AdministrativeRoleId });
                    table.ForeignKey(
                        name: "FK_AdministratorRoles_AdministrativeRoles_AdministrativeRoleId",
                        column: x => x.AdministrativeRoleId,
                        principalTable: "AdministrativeRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AdministratorRoles_AdministratorProfiles_AdministratorProfileId",
                        column: x => x.AdministratorProfileId,
                        principalTable: "AdministratorProfiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AdministrativeRolePermissions",
                columns: table => new
                {
                    AdministrativeRoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministrativeRolePermissions", x => new { x.AdministrativeRoleId, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_AdministrativeRolePermissions_AdministrativeRoles_AdministrativeRoleId",
                        column: x => x.AdministrativeRoleId,
                        principalTable: "AdministrativeRoles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AdministrativeRolePermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetChallenges_Account_Purpose_CreatedOn",
                table: "PasswordResetChallenges",
                columns: ["UserAccountId", "Purpose", "CreatedOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "UX_PasswordResetChallenges_Current_Account_Purpose",
                table: "PasswordResetChallenges",
                columns: ["UserAccountId", "Purpose"],
                unique: true,
                filter: "[InvalidatedOnUtc] IS NULL AND [ConsumedOnUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AdministrativeAuditLogs_ActorUserId_CreatedOnUtc",
                table: "AdministrativeAuditLogs",
                columns: ["ActorUserId", "CreatedOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "IX_AdministrativeAuditLogs_CreatedOnUtc_Id",
                table: "AdministrativeAuditLogs",
                columns: ["CreatedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_AdministrativeAuditLogs_EntityType_EntityId_CreatedOnUtc",
                table: "AdministrativeAuditLogs",
                columns: ["EntityType", "EntityId", "CreatedOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "IX_AdministrativeRolePermissions_PermissionId",
                table: "AdministrativeRolePermissions",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "UX_AdministrativeRoles_NormalizedNameAr",
                table: "AdministrativeRoles",
                column: "NormalizedNameAr",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AdministrativeRoles_NormalizedNameEn",
                table: "AdministrativeRoles",
                column: "NormalizedNameEn",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdministratorProfiles_CreatedOnUtc_Id",
                table: "AdministratorProfiles",
                columns: ["CreatedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_AdministratorProfiles_UserAccountId",
                table: "AdministratorProfiles",
                column: "UserAccountId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdministratorRoles_AdministrativeRoleId",
                table: "AdministratorRoles",
                column: "AdministrativeRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Permissions_Code",
                table: "Permissions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Permissions_Module_IsActive",
                table: "Permissions",
                columns: ["Module", "IsActive"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [UserAccounts] WHERE [Role] = 4)
                    OR EXISTS (SELECT 1 FROM [AdministrativeRoles])
                    OR EXISTS (SELECT 1 FROM [AdministrativeAuditLogs])
                    THROW 51001, 'Administrators, roles, or audit history exist. Restore a reviewed backup or apply a forward fix.', 1;

                UPDATE [PasswordResetChallenges] SET [InvalidatedOnUtc] = SYSUTCDATETIME()
                WHERE [ConsumedOnUtc] IS NULL AND [InvalidatedOnUtc] IS NULL;
                """);

            migrationBuilder.DropTable(
                name: "AdministrativeAuditLogs");

            migrationBuilder.DropTable(
                name: "AdministrativeRolePermissions");

            migrationBuilder.DropTable(
                name: "AdministratorRoles");

            migrationBuilder.DropTable(
                name: "Permissions");

            migrationBuilder.DropTable(
                name: "AdministrativeRoles");

            migrationBuilder.DropTable(
                name: "AdministratorProfiles");

            migrationBuilder.DropIndex(
                name: "IX_PasswordResetChallenges_Account_Purpose_CreatedOn",
                table: "PasswordResetChallenges");

            migrationBuilder.DropIndex(
                name: "UX_PasswordResetChallenges_Current_Account_Purpose",
                table: "PasswordResetChallenges");

            migrationBuilder.DropColumn(
                name: "LastLoginOnUtc",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "CredentialVersionAtCreation",
                table: "PasswordResetChallenges");

            migrationBuilder.DropColumn(
                name: "Purpose",
                table: "PasswordResetChallenges");

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetChallenges_UserAccountId_CreatedOnUtc",
                table: "PasswordResetChallenges",
                columns: ["UserAccountId", "CreatedOnUtc"]);

            migrationBuilder.CreateIndex(
                name: "UX_PasswordResetChallenges_Current_UserAccountId",
                table: "PasswordResetChallenges",
                column: "UserAccountId",
                unique: true,
                filter: "[InvalidatedOnUtc] IS NULL AND [ConsumedOnUtc] IS NULL");
        }
    }
}
