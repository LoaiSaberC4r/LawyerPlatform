using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSocialMediaManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SocialMediaLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Platform = table.Column<int>(type: "int", nullable: false),
                    Url = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SocialMediaLinks", x => x.Id);
                    table.CheckConstraint("CK_SocialMediaLinks_ActiveUrl", "[IsActive] = 0 OR ([Url] IS NOT NULL AND LTRIM(RTRIM([Url])) <> '')");
                    table.CheckConstraint("CK_SocialMediaLinks_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 9");
                    table.CheckConstraint("CK_SocialMediaLinks_Platform", "[Platform] BETWEEN 1 AND 9");
                });

            migrationBuilder.InsertData(
                table: "SocialMediaLinks",
                columns: ["Id", "CreatedOnUtc", "DisplayOrder", "IsActive", "ModifiedOnUtc", "Platform", "Url"],
                values: new object[,]
                {
                    { new Guid("23070000-0000-4000-8000-000000000001"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 1, false, null, 1, null },
                    { new Guid("23070000-0000-4000-8000-000000000002"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 2, false, null, 2, null },
                    { new Guid("23070000-0000-4000-8000-000000000003"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 3, false, null, 3, null },
                    { new Guid("23070000-0000-4000-8000-000000000004"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 4, false, null, 4, null },
                    { new Guid("23070000-0000-4000-8000-000000000005"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 5, false, null, 5, null },
                    { new Guid("23070000-0000-4000-8000-000000000006"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 6, false, null, 6, null },
                    { new Guid("23070000-0000-4000-8000-000000000007"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 7, false, null, 7, null },
                    { new Guid("23070000-0000-4000-8000-000000000008"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 8, false, null, 8, null },
                    { new Guid("23070000-0000-4000-8000-000000000009"), new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 9, false, null, 9, null }
                });

            migrationBuilder.CreateIndex(
                name: "UX_SocialMediaLinks_DisplayOrder",
                table: "SocialMediaLinks",
                column: "DisplayOrder",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_SocialMediaLinks_Platform",
                table: "SocialMediaLinks",
                column: "Platform",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SocialMediaLinks");
        }
    }
}
