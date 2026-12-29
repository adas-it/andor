using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Assets.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBrokersAndParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrokerEntries",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PaymentMethodId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrokerEntries_Assets_BrokerId",
                        column: x => x.BrokerId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BrokerParts",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Color = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: true),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SubjectType = table.Column<int>(type: "int", nullable: true),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrokerParts_Assets_BrokerId",
                        column: x => x.BrokerId,
                        principalSchema: "Assets",
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BrokerPartTargets",
                schema: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrokerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BucketKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    TargetPercent = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    CurrentPercent = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    Color = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrokerPartTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrokerPartTargets_BrokerParts_PartId",
                        column: x => x.PartId,
                        principalSchema: "Assets",
                        principalTable: "BrokerParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerEntries_AccountId_BrokerId_Date",
                schema: "Assets",
                table: "BrokerEntries",
                columns: new[] { "AccountId", "BrokerId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerEntries_BrokerId",
                schema: "Assets",
                table: "BrokerEntries",
                column: "BrokerId");

            migrationBuilder.CreateIndex(
                name: "IX_BrokerEntries_MovementId",
                schema: "Assets",
                table: "BrokerEntries",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_BrokerParts_AccountId_BrokerId",
                schema: "Assets",
                table: "BrokerParts",
                columns: new[] { "AccountId", "BrokerId" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerParts_AccountId_SubjectType_SubjectId",
                schema: "Assets",
                table: "BrokerParts",
                columns: new[] { "AccountId", "SubjectType", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_BrokerParts_BrokerId",
                schema: "Assets",
                table: "BrokerParts",
                column: "BrokerId");

            migrationBuilder.CreateIndex(
                name: "IX_BrokerPartTargets_PartId",
                schema: "Assets",
                table: "BrokerPartTargets",
                column: "PartId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrokerEntries",
                schema: "Assets");

            migrationBuilder.DropTable(
                name: "BrokerPartTargets",
                schema: "Assets");

            migrationBuilder.DropTable(
                name: "BrokerParts",
                schema: "Assets");
        }
    }
}
