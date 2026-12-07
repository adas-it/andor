using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OutboxNextAttempt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptOn",
                schema: "SubscriptionsOutbox",
                table: "OutboxMessages",
                type: "datetimeoffset",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NextAttemptOn",
                schema: "SubscriptionsOutbox",
                table: "OutboxMessages");
        }
    }
}
