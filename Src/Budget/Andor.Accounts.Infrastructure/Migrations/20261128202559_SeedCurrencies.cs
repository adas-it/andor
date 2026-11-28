using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <summary>
    /// Seeds the currencies the app offers (BRL, USD, EUR) with the ids of <c>Andor.Shared.Lookups.Currency</c>. A
    /// currency whose ISO code already exists is left alone: the BRL created at startup by an older
    /// <c>SeedDefaultCurrencyAsync</c> (random id) is already referenced by accounts.
    /// </summary>
    public partial class SeedCurrencies : Migration
    {
        private static readonly (string Id, string Iso, string Name, string Symbol)[] Currencies =
        [
            ("23c4a34f-53c5-44e3-aca6-a6733358e906", "BRL", "Real Brasileiro", "R$"),
            ("01994953-f745-73f4-85b3-03b5aad12591", "USD", "US Dollar", "$"),
            ("81f2562e-c81f-4ab8-8a78-184cba8269f9", "EUR", "Euro", "€"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (id, iso, name, symbol) in Currencies)
            {
                migrationBuilder.Sql($"""
                    IF NOT EXISTS (SELECT 1 FROM [Accounts].[Currency] WHERE [Iso] = N'{iso}')
                        INSERT INTO [Accounts].[Currency] ([Id], [Iso], [Name], [Symbol])
                        VALUES ('{id}', N'{iso}', N'{name}', N'{symbol}');
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only rows this migration inserted (lookup ids) and that no account uses.
            foreach (var (id, _, _, _) in Currencies)
            {
                migrationBuilder.Sql($"""
                    DELETE FROM [Accounts].[Currency]
                    WHERE [Id] = '{id}'
                      AND NOT EXISTS (SELECT 1 FROM [Accounts].[Account] WHERE [CurrencyId] = '{id}');
                    """);
            }
        }
    }
}
