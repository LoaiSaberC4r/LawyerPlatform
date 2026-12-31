using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LawyerPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LawyerReviewsAndStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LawyerReviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConsultationRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LawyerProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Rating = table.Column<int>(type: "int", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IdentityMode = table.Column<int>(type: "int", nullable: false),
                    MaskedName = table.Column<string>(type: "nvarchar(210)", maxLength: 210, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FirstPublishedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PublishedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ModeratedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ModeratedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModerationReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RequiresModeration = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LawyerReviews", x => x.Id);
                    table.CheckConstraint("CK_LawyerReviews_Deletion", "([IsDeleted] = 0 AND [DeletedOnUtc] IS NULL) OR ([IsDeleted] = 1 AND [DeletedOnUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_LawyerReviews_Rating", "[Rating] BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_LawyerReviews_State", "[Status] BETWEEN 1 AND 4 AND [IdentityMode] IN (1,2) AND ([Status] <> 2 OR ([FirstPublishedOnUtc] IS NOT NULL AND [RequiresModeration] = 0))");
                    table.ForeignKey(
                        name: "FK_LawyerReviews_ClientProfiles_ClientProfileId",
                        column: x => x.ClientProfileId,
                        principalTable: "ClientProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LawyerReviews_ConsultationRequests_ConsultationRequestId",
                        column: x => x.ConsultationRequestId,
                        principalTable: "ConsultationRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LawyerReviews_LawyerProfiles_LawyerProfileId",
                        column: x => x.LawyerProfileId,
                        principalTable: "LawyerProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LawyerStatistics",
                columns: table => new
                {
                    LawyerProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RatingSum = table.Column<long>(type: "bigint", nullable: false),
                    ReviewsCount = table.Column<long>(type: "bigint", nullable: false),
                    AverageRating = table.Column<decimal>(type: "decimal(20,15)", precision: 20, scale: 15, nullable: true),
                    FiveStarCount = table.Column<long>(type: "bigint", nullable: false),
                    FourStarCount = table.Column<long>(type: "bigint", nullable: false),
                    ThreeStarCount = table.Column<long>(type: "bigint", nullable: false),
                    TwoStarCount = table.Column<long>(type: "bigint", nullable: false),
                    OneStarCount = table.Column<long>(type: "bigint", nullable: false),
                    ConfirmedBookingsCount = table.Column<long>(type: "bigint", nullable: false),
                    CompletedConsultationsCount = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LawyerStatistics", x => x.LawyerProfileId);
                    table.CheckConstraint("CK_LawyerStatistics_Average", "([ReviewsCount]=0 AND [AverageRating] IS NULL) OR ([ReviewsCount]>0 AND [AverageRating] IS NOT NULL AND [AverageRating] BETWEEN 1 AND 5)");
                    table.CheckConstraint("CK_LawyerStatistics_Bookings", "[CompletedConsultationsCount]>=0 AND [ConfirmedBookingsCount]>=[CompletedConsultationsCount]");
                    table.CheckConstraint("CK_LawyerStatistics_Distribution", "[OneStarCount]>=0 AND [TwoStarCount]>=0 AND [ThreeStarCount]>=0 AND [FourStarCount]>=0 AND [FiveStarCount]>=0 AND [ReviewsCount]=[OneStarCount]+[TwoStarCount]+[ThreeStarCount]+[FourStarCount]+[FiveStarCount] AND [RatingSum]=[OneStarCount]+2*[TwoStarCount]+3*[ThreeStarCount]+4*[FourStarCount]+5*[FiveStarCount]");
                    table.ForeignKey(
                        name: "FK_LawyerStatistics_LawyerProfiles_LawyerProfileId",
                        column: x => x.LawyerProfileId,
                        principalTable: "LawyerProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LawyerReviewHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Rating = table.Column<int>(type: "int", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IdentityMode = table.Column<int>(type: "int", nullable: false),
                    ModeratorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ChangedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LawyerReviewHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LawyerReviewHistory_LawyerReviews_ReviewId",
                        column: x => x.ReviewId,
                        principalTable: "LawyerReviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsultationRequests_Id_LawyerProfileId_ClientProfileId",
                table: "ConsultationRequests",
                columns: ["Id", "LawyerProfileId", "ClientProfileId"],
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerReviewHistory_ReviewId_ChangedOnUtc_Id",
                table: "LawyerReviewHistory",
                columns: ["ReviewId", "ChangedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerReviews_ClientProfileId_CreatedOnUtc_Id",
                table: "LawyerReviews",
                columns: ["ClientProfileId", "CreatedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerReviews_ConsultationRequestId",
                table: "LawyerReviews",
                column: "ConsultationRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerReviews_LawyerProfileId_Status_IsDeleted_CreatedOnUtc_Id",
                table: "LawyerReviews",
                columns: ["LawyerProfileId", "Status", "IsDeleted", "CreatedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerReviews_Status_IsDeleted_CreatedOnUtc_Id",
                table: "LawyerReviews",
                columns: ["Status", "IsDeleted", "CreatedOnUtc", "Id"]);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerStatistics_AverageRating_ReviewsCount",
                table: "LawyerStatistics",
                columns: ["AverageRating", "ReviewsCount"]);

            migrationBuilder.CreateIndex(
                name: "IX_LawyerStatistics_CompletedConsultationsCount",
                table: "LawyerStatistics",
                column: "CompletedConsultationsCount");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerStatistics_ConfirmedBookingsCount",
                table: "LawyerStatistics",
                column: "ConfirmedBookingsCount");

            migrationBuilder.CreateIndex(
                name: "IX_LawyerStatistics_ReviewsCount",
                table: "LawyerStatistics",
                column: "ReviewsCount");

            // A composite EF principal key would make ClientProfileId required on guest consultations.
            migrationBuilder.Sql("""
                ALTER TABLE dbo.LawyerReviews ADD CONSTRAINT FK_LawyerReviews_ConsultationOwner
                    FOREIGN KEY (ConsultationRequestId, LawyerProfileId, ClientProfileId)
                    REFERENCES dbo.ConsultationRequests (Id, LawyerProfileId, ClientProfileId);
                """);

            migrationBuilder.Sql("""
                EXEC(N'CREATE PROCEDURE dbo.ReconcileLawyerStatistics
                    @LawyerProfileId uniqueidentifier = NULL, @All bit = 0, @Apply bit = 0
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    IF (@LawyerProfileId IS NULL AND ISNULL(@All,0) <> 1) OR (@LawyerProfileId IS NOT NULL AND @All = 1)
                        THROW 51001, ''Choose a lawyer or a full reconciliation.'', 1;
                    BEGIN TRANSACTION;
                    -- Take the same per-lawyer write lock before reading any contributions.
                    -- Range locking protects missing rows during registration and backfill.
                    SELECT l.Id, s.LawyerProfileId AS ExistingId
                    INTO #Targets
                    FROM dbo.LawyerProfiles l WITH (HOLDLOCK)
                    LEFT JOIN dbo.LawyerStatistics s WITH (UPDLOCK,HOLDLOCK) ON s.LawyerProfileId = l.Id
                    WHERE @All = 1 OR l.Id = @LawyerProfileId
                    OPTION (RECOMPILE);
                    CREATE UNIQUE CLUSTERED INDEX IX_Targets ON #Targets(Id);

                    WITH Reviews AS (
                        SELECT r.LawyerProfileId, COUNT_BIG(*) AS N, SUM(CONVERT(bigint,r.Rating)) AS Total,
                            COUNT_BIG(CASE WHEN r.Rating=1 THEN 1 END) AS R1,
                            COUNT_BIG(CASE WHEN r.Rating=2 THEN 1 END) AS R2,
                            COUNT_BIG(CASE WHEN r.Rating=3 THEN 1 END) AS R3,
                            COUNT_BIG(CASE WHEN r.Rating=4 THEN 1 END) AS R4,
                            COUNT_BIG(CASE WHEN r.Rating=5 THEN 1 END) AS R5
                        FROM dbo.LawyerReviews r JOIN #Targets x ON x.Id=r.LawyerProfileId
                        WHERE r.Status=2 AND r.IsDeleted=0 GROUP BY r.LawyerProfileId
                    ), Bookings AS (
                        SELECT c.LawyerProfileId, COUNT_BIG(*) AS Confirmed,
                            COUNT_BIG(CASE WHEN c.Status=5 THEN 1 END) AS Completed
                        FROM dbo.ConsultationRequests c JOIN #Targets x ON x.Id=c.LawyerProfileId
                        WHERE c.Status IN (3,5) GROUP BY c.LawyerProfileId
                    )
                    SELECT x.Id, x.ExistingId, ISNULL(r.N,0) AS N, ISNULL(r.Total,0) AS Total,
                        CONVERT(decimal(20,15),CONVERT(decimal(19,0),r.Total)/NULLIF(r.N,0)) AS AverageRating,
                        ISNULL(r.R1,0) AS R1, ISNULL(r.R2,0) AS R2, ISNULL(r.R3,0) AS R3,
                        ISNULL(r.R4,0) AS R4, ISNULL(r.R5,0) AS R5,
                        ISNULL(b.Confirmed,0) AS Confirmed, ISNULL(b.Completed,0) AS Completed
                    INTO #Expected FROM #Targets x
                    LEFT JOIN Reviews r ON r.LawyerProfileId=x.Id
                    LEFT JOIN Bookings b ON b.LawyerProfileId=x.Id;

                    DELETE e FROM #Expected e JOIN dbo.LawyerStatistics s ON s.LawyerProfileId=e.Id
                    WHERE s.ReviewsCount=e.N AND s.RatingSum=e.Total AND ISNULL(s.AverageRating,0)=ISNULL(e.AverageRating,0)
                      AND s.OneStarCount=e.R1 AND s.TwoStarCount=e.R2 AND s.ThreeStarCount=e.R3
                      AND s.FourStarCount=e.R4 AND s.FiveStarCount=e.R5
                      AND s.ConfirmedBookingsCount=e.Confirmed AND s.CompletedConsultationsCount=e.Completed;

                    IF @Apply = 1
                    BEGIN
                        INSERT dbo.LawyerStatistics (LawyerProfileId, ReviewsCount, RatingSum, AverageRating, OneStarCount,
                            TwoStarCount, ThreeStarCount, FourStarCount, FiveStarCount, ConfirmedBookingsCount,
                            CompletedConsultationsCount, UpdatedOnUtc)
                        SELECT Id,N,Total,AverageRating,R1,R2,R3,R4,R5,Confirmed,Completed,SYSUTCDATETIME()
                        FROM #Expected WHERE ExistingId IS NULL;
                        UPDATE s SET ReviewsCount=e.N, RatingSum=e.Total, AverageRating=e.AverageRating,
                            OneStarCount=e.R1, TwoStarCount=e.R2, ThreeStarCount=e.R3, FourStarCount=e.R4,
                            FiveStarCount=e.R5, ConfirmedBookingsCount=e.Confirmed,
                            CompletedConsultationsCount=e.Completed, UpdatedOnUtc=SYSUTCDATETIME()
                        FROM dbo.LawyerStatistics s JOIN #Expected e ON e.ExistingId=s.LawyerProfileId;
                    END
                    COMMIT TRANSACTION;
                    SELECT COUNT_BIG(*) AS InconsistentRows, @Apply AS Applied FROM #Expected;
                END');
                """);
            migrationBuilder.Sql("EXEC dbo.ReconcileLawyerStatistics @All=1, @Apply=1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE dbo.ReconcileLawyerStatistics;");
            migrationBuilder.DropTable(
                name: "LawyerReviewHistory");

            migrationBuilder.DropTable(
                name: "LawyerStatistics");

            migrationBuilder.DropTable(
                name: "LawyerReviews");

            migrationBuilder.DropIndex(
                name: "IX_ConsultationRequests_Id_LawyerProfileId_ClientProfileId",
                table: "ConsultationRequests");
        }
    }
}
