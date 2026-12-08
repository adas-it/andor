using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountCountry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Country",
                schema: "Accounts",
                table: "Account",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "ZZ");

            // Existing accounts are test data: the country comes from the currency.
            migrationBuilder.Sql(@"
                UPDATE a SET a.[Country] = CASE c.[Iso] WHEN 'EUR' THEN 'PT' WHEN 'BRL' THEN 'BR' ELSE 'ZZ' END
                FROM [Accounts].[Account] a
                JOIN [Accounts].[Currency] c ON c.[Id] = a.[CurrencyId];
            ");

            // MB WAY and Multibanco reference: new system templates, linked to the Portuguese accounts.
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] WHERE [Id] = 'a1d7e3b0-6c24-4f58-9b1e-3d5a7c9e1f44')
                    INSERT INTO [Accounts].[PaymentMethod] ([Id], [Owner], [Name], [Description], [Type], [Kind], [IsDeleted])
                    VALUES ('a1d7e3b0-6c24-4f58-9b1e-3d5a7c9e1f44', NULL, 'payment_method_mbway', '', 2, 10, 0);
                IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] WHERE [Id] = 'e4b92f6a-0d31-4a7c-8e55-2f9c1b7d6a55')
                    INSERT INTO [Accounts].[PaymentMethod] ([Id], [Owner], [Name], [Description], [Type], [Kind], [IsDeleted])
                    VALUES ('e4b92f6a-0d31-4a7c-8e55-2f9c1b7d6a55', NULL, 'payment_method_multibanco', '', 2, 11, 0);

                INSERT INTO [Accounts].[AccountPaymentMethod] ([AccountId], [PaymentMethodId], [Order], [IsActive])
                SELECT a.[Id], t.[Id],
                       ISNULL((SELECT MAX(apm.[Order]) FROM [Accounts].[AccountPaymentMethod] apm WHERE apm.[AccountId] = a.[Id]), 0) + t.[Rank], 1
                FROM [Accounts].[Account] a
                CROSS JOIN (VALUES ('a1d7e3b0-6c24-4f58-9b1e-3d5a7c9e1f44', 1),
                                   ('e4b92f6a-0d31-4a7c-8e55-2f9c1b7d6a55', 2)) AS t([Id], [Rank])
                WHERE a.[Country] = 'PT'
                  AND NOT EXISTS (SELECT 1 FROM [Accounts].[AccountPaymentMethod] x
                                  WHERE x.[AccountId] = a.[Id] AND x.[PaymentMethodId] = t.[Id]);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DELETE FROM [Accounts].[AccountPaymentMethod] WHERE [PaymentMethodId] IN
                    ('a1d7e3b0-6c24-4f58-9b1e-3d5a7c9e1f44', 'e4b92f6a-0d31-4a7c-8e55-2f9c1b7d6a55');
                DELETE FROM [Accounts].[PaymentMethod] WHERE [Id] IN
                    ('a1d7e3b0-6c24-4f58-9b1e-3d5a7c9e1f44', 'e4b92f6a-0d31-4a7c-8e55-2f9c1b7d6a55');
            ");

            migrationBuilder.DropColumn(
                name: "Country",
                schema: "Accounts",
                table: "Account");
        }
    }
}
