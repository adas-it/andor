using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Goals.Infrastructure.Migrations
{
    /// <summary>
    /// Adds project quotes (e.g. car rental / hotel / flight comparisons), day-by-day trip itinerary items,
    /// and pre-trip / packing checklist items linked to <c>Goals</c>.
    /// </summary>
    [DbContext(typeof(GoalsContext))]
    [Migration("20270101230000_AddProjectQuotesItineraryAndChecklist")]
    public partial class AddProjectQuotesItineraryAndChecklist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectQuotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GroupName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Category = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    ConvertedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CancellationUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Pros = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Cons = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    BookingCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    MetadataJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    LinkedTaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectQuotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectQuotes_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TripItineraryItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayNumber = table.Column<int>(type: "int", nullable: true),
                    TimeSlot = table.Column<int>(type: "int", nullable: false),
                    StartTime = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    LocationName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    MapUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EstimatedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    BookingStatus = table.Column<int>(type: "int", nullable: false),
                    BookingCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    LinkedQuoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LinkedTaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripItineraryItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripItineraryItems_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectChecklistItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Category = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    AssigneeName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    IsDone = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectChecklistItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectChecklistItems_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectQuotes_AccountId_GoalId_GroupName",
                table: "ProjectQuotes",
                columns: new[] { "AccountId", "GoalId", "GroupName" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectQuotes_GoalId",
                table: "ProjectQuotes",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_TripItineraryItems_AccountId_GoalId_DayNumber_SortOrder",
                table: "TripItineraryItems",
                columns: new[] { "AccountId", "GoalId", "DayNumber", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_TripItineraryItems_GoalId",
                table: "TripItineraryItems",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectChecklistItems_AccountId_GoalId_Category_SortOrder",
                table: "ProjectChecklistItems",
                columns: new[] { "AccountId", "GoalId", "Category", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectChecklistItems_GoalId",
                table: "ProjectChecklistItems",
                column: "GoalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ProjectChecklistItems");
            migrationBuilder.DropTable(name: "TripItineraryItems");
            migrationBuilder.DropTable(name: "ProjectQuotes");
        }
    }
}
