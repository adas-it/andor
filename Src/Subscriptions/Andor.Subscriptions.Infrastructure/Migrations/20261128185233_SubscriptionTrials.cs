using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SubscriptionTrials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TrialEndsAt",
                schema: "Subscriptions",
                table: "Subscription",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TrialStartedAt",
                schema: "Subscriptions",
                table: "BillingCustomer",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrialEndsAt",
                schema: "Subscriptions",
                table: "Subscription");

            migrationBuilder.DropColumn(
                name: "TrialStartedAt",
                schema: "Subscriptions",
                table: "BillingCustomer");
        }
    }
}
