using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Users.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PublicThumb : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AvatarSharing",
                schema: "Users",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublicThumb = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AvatarSharing", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "ThumbSearchCount",
                schema: "Users",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Used = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThumbSearchCount", x => x.UserId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AvatarSharing",
                schema: "Users");

            migrationBuilder.DropTable(
                name: "ThumbSearchCount",
                schema: "Users");
        }
    }
}
