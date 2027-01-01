using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Subscriptions.Infrastructure.Migrations
{
    /// <summary>
    /// Adds yearly billing support and optional mobile store product ids (Apple App Store / Google Play) to
    /// <c>PlanPrice</c>, updates unlinked Pro/Plus monthly prices (1.49 / 2.49), and seeds yearly prices
    /// (12.99 / 19.99) when not present yet.
    /// </summary>
    [DbContext(typeof(SubscriptionsContext))]
    [Migration("20270101202000_AddYearlyPricesAndStoreIds")]
    public partial class AddYearlyPricesAndStoreIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AppleProductId",
                schema: "Subscription",
                table: "PlanPrice",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoogleProductId",
                schema: "Subscription",
                table: "PlanPrice",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanPrice_PlanId_Interval_ValidTo",
                schema: "Subscription",
                table: "PlanPrice",
                columns: new[] { "PlanId", "Interval", "ValidTo" });

            // Update open unlinked monthly prices to the new Lemven launch pricing.
            migrationBuilder.Sql("""
                UPDATE [Subscription].[PlanPrice]
                SET [AmountMinor] = 149
                WHERE [PlanId] = '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002'
                  AND [Interval] = N'month'
                  AND [ValidTo] IS NULL
                  AND [ProviderPriceId] IS NULL;

                UPDATE [Subscription].[PlanPrice]
                SET [AmountMinor] = 249
                WHERE [PlanId] = '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003'
                  AND [Interval] = N'month'
                  AND [ValidTo] IS NULL
                  AND [ProviderPriceId] IS NULL;

                IF NOT EXISTS (
                    SELECT 1 FROM [Subscription].[PlanPrice]
                    WHERE [PlanId] = '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002'
                      AND [Interval] = N'year'
                      AND [ValidTo] IS NULL
                )
                BEGIN
                    INSERT INTO [Subscription].[PlanPrice] ([Id], [PlanId], [Currency], [AmountMinor], [Interval], [ProviderPriceId], [AppleProductId], [GoogleProductId], [ValidFrom], [ValidTo])
                    VALUES ('1f4d3b1e-0c6a-4d0e-9f53-7e2a20000102', '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000002', N'EUR', 1299, N'year', NULL, NULL, NULL, '2027-01-01 00:00:00', NULL);
                END;

                IF NOT EXISTS (
                    SELECT 1 FROM [Subscription].[PlanPrice]
                    WHERE [PlanId] = '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003'
                      AND [Interval] = N'year'
                      AND [ValidTo] IS NULL
                )
                BEGIN
                    INSERT INTO [Subscription].[PlanPrice] ([Id], [PlanId], [Currency], [AmountMinor], [Interval], [ProviderPriceId], [AppleProductId], [GoogleProductId], [ValidFrom], [ValidTo])
                    VALUES ('1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003', '1f4d3b1e-0c6a-4d0e-9f53-7e2a10000003', N'EUR', 1999, N'year', NULL, NULL, NULL, '2027-01-01 00:00:00', NULL);
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [Subscription].[PlanPrice]
                WHERE [Id] IN ('1f4d3b1e-0c6a-4d0e-9f53-7e2a20000102', '1f4d3b1e-0c6a-4d0e-9f53-7e2a20000103');
                """);

            migrationBuilder.DropIndex(
                name: "IX_PlanPrice_PlanId_Interval_ValidTo",
                schema: "Subscription",
                table: "PlanPrice");

            migrationBuilder.DropColumn(
                name: "AppleProductId",
                schema: "Subscription",
                table: "PlanPrice");

            migrationBuilder.DropColumn(
                name: "GoogleProductId",
                schema: "Subscription",
                table: "PlanPrice");
        }
    }
}
