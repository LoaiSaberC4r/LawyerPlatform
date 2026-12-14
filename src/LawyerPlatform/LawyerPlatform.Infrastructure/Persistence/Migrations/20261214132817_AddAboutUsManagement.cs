using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAboutUsManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AboutUsSections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionType = table.Column<int>(type: "int", nullable: false),
                    TitleAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TitleEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ContentAr = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ContentEn = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ImageStorageKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AboutUsSections", x => x.Id);
                    table.CheckConstraint("CK_AboutUsSections_Active", "[IsActive] = 0 OR (\n    COALESCE(LTRIM(RTRIM([TitleAr])), '') <> '' AND COALESCE(LTRIM(RTRIM([TitleEn])), '') <> '' AND\n    COALESCE(LTRIM(RTRIM([ContentAr])), '') <> '' AND COALESCE(LTRIM(RTRIM([ContentEn])), '') <> '')");
                    table.CheckConstraint("CK_AboutUsSections_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_AboutUsSections_Identity", "([SectionType] = 1 AND [Id] = '23080000-0000-4000-8000-000000000001') OR ([SectionType] = 2 AND [Id] = '23080000-0000-4000-8000-000000000002') OR ([SectionType] = 3 AND [Id] = '23080000-0000-4000-8000-000000000003') OR ([SectionType] = 4 AND [Id] = '23080000-0000-4000-8000-000000000004')");
                });

            migrationBuilder.CreateTable(
                name: "AboutUsServices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TitleAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TitleEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DescriptionAr = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ImageStorageKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AboutUsServices", x => x.Id);
                    table.CheckConstraint("CK_AboutUsServices_Active", "[IsActive] = 0 OR (\n    COALESCE(LTRIM(RTRIM([TitleAr])), '') <> '' AND COALESCE(LTRIM(RTRIM([TitleEn])), '') <> '' AND\n    COALESCE(LTRIM(RTRIM([DescriptionAr])), '') <> '' AND COALESCE(LTRIM(RTRIM([DescriptionEn])), '') <> '')");
                    table.CheckConstraint("CK_AboutUsServices_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 30");
                    table.CheckConstraint("CK_AboutUsServices_Parent", "[SectionId] = '23080000-0000-4000-8000-000000000004'");
                    table.ForeignKey(
                        name: "FK_AboutUsServices_AboutUsSections_SectionId",
                        column: x => x.SectionId,
                        principalTable: "AboutUsSections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "AboutUsSections",
                columns: ["Id", "ContentAr", "ContentEn", "CreatedOnUtc", "DisplayOrder", "ImageStorageKey", "IsActive", "ModifiedOnUtc", "SectionType", "TitleAr", "TitleEn"],
                values: new object[,]
                {
                    { new Guid("23080000-0000-4000-8000-000000000001"), null, null, new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 1, null, false, null, 1, null, null },
                    { new Guid("23080000-0000-4000-8000-000000000002"), null, null, new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 2, null, false, null, 2, null, null },
                    { new Guid("23080000-0000-4000-8000-000000000003"), null, null, new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 3, null, false, null, 3, null, null },
                    { new Guid("23080000-0000-4000-8000-000000000004"), null, null, new DateTime(2026, 12, 14, 0, 0, 0, 0, DateTimeKind.Utc), 4, null, false, null, 4, null, null }
                });

            migrationBuilder.CreateIndex(
                name: "UX_AboutUsSections_DisplayOrder",
                table: "AboutUsSections",
                column: "DisplayOrder",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AboutUsSections_SectionType",
                table: "AboutUsSections",
                column: "SectionType",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AboutUsServices_SectionId_DisplayOrder",
                table: "AboutUsServices",
                columns: ["SectionId", "DisplayOrder"],
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AboutUsServices");

            migrationBuilder.DropTable(
                name: "AboutUsSections");
        }
    }
}
