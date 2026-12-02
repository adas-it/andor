using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CategoriesAndPaymentMethods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClosingDay",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DueDay",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "HolderUserId",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "Limit",
                schema: "Accounts",
                table: "PaymentMethod",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Avatar",
                schema: "Accounts",
                table: "Category",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "Accounts",
                table: "Category",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultPaymentMethodId",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasDefaultPaymentMethodOverride",
                schema: "Accounts",
                table: "AccountSubCategory",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountPaymentMethod",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountPaymentMethod",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "Avatar",
                schema: "Accounts",
                table: "AccountCategory",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "Accounts",
                table: "AccountCategory",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountCategory",
                type: "nvarchar(70)",
                maxLength: 70,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MemberProfile",
                schema: "Accounts",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Initials = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemberProfile", x => x.UserId);
                });

            // ---------------------------------------------------------------- data
            // Review list of payment methods whose kind could not be inferred (they get Transfer).
            migrationBuilder.Sql(@"
                IF OBJECT_ID(N'[Accounts].[PaymentMethodKindBackfill]') IS NULL
                CREATE TABLE [Accounts].[PaymentMethodKindBackfill] (
                    [PaymentMethodId] uniqueidentifier NOT NULL PRIMARY KEY,
                    [Name] nvarchar(70) NOT NULL,
                    [AssignedKind] int NOT NULL,
                    [Reason] nvarchar(200) NOT NULL,
                    [CreatedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
            ");

            // Kind of the seeded templates (their names are i18n keys).
            migrationBuilder.Sql(@"
                UPDATE [Accounts].[PaymentMethod] SET [Kind] = CASE [Name]
                    WHEN 'payment_method_a_cash' THEN 1
                    WHEN 'payment_method_cash' THEN 1
                    WHEN 'payment_method_b_debit_card' THEN 2
                    WHEN 'payment_method_c_transfer' THEN 5
                    WHEN 'payment_method_transfer' THEN 5
                    WHEN 'payment_method_d_automatic_debit' THEN 6
                    WHEN 'payment_method_e_withheld_at_source' THEN 8
                    ELSE 5 END
                WHERE [Owner] IS NULL;

                -- Custom methods: by name (pt-BR / en / es).
                UPDATE [Accounts].[PaymentMethod] SET [Kind] = CASE
                    WHEN LOWER([Name]) LIKE '%pix%' THEN 4
                    WHEN LOWER([Name]) LIKE N'%débito autom%' OR LOWER([Name]) LIKE '%debito autom%' OR LOWER([Name]) LIKE '%automatic debit%' THEN 6
                    WHEN LOWER([Name]) LIKE N'%débito%' OR LOWER([Name]) LIKE '%debito%' OR LOWER([Name]) LIKE '%debit%' THEN 2
                    WHEN LOWER([Name]) LIKE '%dinheiro%' OR LOWER([Name]) LIKE '%cash%' OR LOWER([Name]) LIKE '%efectivo%' THEN 1
                    WHEN LOWER([Name]) LIKE '%boleto%' THEN 7
                    WHEN LOWER([Name]) LIKE '%retid%' OR LOWER([Name]) LIKE '%withheld%' THEN 8
                    WHEN LOWER([Name]) LIKE '%transf%' THEN 5
                    ELSE 5 END
                WHERE [Owner] IS NOT NULL;

                INSERT INTO [Accounts].[PaymentMethodKindBackfill] ([PaymentMethodId], [Name], [AssignedKind], [Reason])
                SELECT pm.[Id], pm.[Name], pm.[Kind],
                       CASE WHEN pm.[Owner] IS NULL THEN 'template without a known kind (old credit card bill method?)'
                            ELSE 'custom method: kind not recognised from the name' END
                FROM [Accounts].[PaymentMethod] pm
                WHERE pm.[Kind] = 5
                  AND pm.[Name] NOT IN ('payment_method_c_transfer', 'payment_method_transfer')
                  AND LOWER(pm.[Name]) NOT LIKE '%transf%'
                  AND NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethodKindBackfill] b WHERE b.[PaymentMethodId] = pm.[Id]);
            ");

            // New system templates: Pix, Boleto and 'Pagamento de fatura', linked to every account.
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] WHERE [Id] = '3f1c2a8e-5b7d-4e1a-9c6f-0a4b8d2e7f11')
                    INSERT INTO [Accounts].[PaymentMethod] ([Id], [Owner], [Name], [Description], [Type], [Kind], [IsDeleted])
                    VALUES ('3f1c2a8e-5b7d-4e1a-9c6f-0a4b8d2e7f11', NULL, 'payment_method_pix', '', 2, 4, 0);
                IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] WHERE [Id] = '7a9d4c2b-1e6f-4b8a-a3d5-6c0e9f1b2a22')
                    INSERT INTO [Accounts].[PaymentMethod] ([Id], [Owner], [Name], [Description], [Type], [Kind], [IsDeleted])
                    VALUES ('7a9d4c2b-1e6f-4b8a-a3d5-6c0e9f1b2a22', NULL, 'payment_method_boleto', '', 2, 7, 0);
                IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] WHERE [Id] = 'c5e8b1f4-9a2d-4c7e-8b6a-2d4f0e3a5b33')
                    INSERT INTO [Accounts].[PaymentMethod] ([Id], [Owner], [Name], [Description], [Type], [Kind], [IsDeleted])
                    VALUES ('c5e8b1f4-9a2d-4c7e-8b6a-2d4f0e3a5b33', NULL, 'payment_method_invoice_payment', '', 2, 9, 0);

                INSERT INTO [Accounts].[AccountPaymentMethod] ([AccountId], [PaymentMethodId], [Order], [IsActive])
                SELECT a.[Id], t.[Id],
                       ISNULL((SELECT MAX(apm.[Order]) FROM [Accounts].[AccountPaymentMethod] apm WHERE apm.[AccountId] = a.[Id]), 0) + t.[Rank], 1
                FROM [Accounts].[Account] a
                CROSS JOIN (VALUES ('3f1c2a8e-5b7d-4e1a-9c6f-0a4b8d2e7f11', 1),
                                   ('7a9d4c2b-1e6f-4b8a-a3d5-6c0e9f1b2a22', 2),
                                   ('c5e8b1f4-9a2d-4c7e-8b6a-2d4f0e3a5b33', 3)) AS t([Id], [Rank])
                WHERE NOT EXISTS (SELECT 1 FROM [Accounts].[AccountPaymentMethod] x
                                  WHERE x.[AccountId] = a.[Id] AND x.[PaymentMethodId] = t.[Id]);
            ");

            // Templates that only differed by the old Type ('Dinheiro' and 'Transferência' were there twice): keep one.
            foreach (var (drop, keep) in new[]
                     {
                         ("a2bf0c1f-941d-41e0-9dc1-578e7c232e2f", "b05246de-8fc0-481a-80be-9197f6db3fb2"), // cash
                         ("d463630d-308b-4b88-a764-cb8592ac93d1", "45e87b93-f001-44b4-a7a6-a099618a3042"), // transfer
                     })
            {
                migrationBuilder.Sql($@"
                    UPDATE [Accounts].[FinancialMovement] SET [PaymentMethodId] = '{keep}' WHERE [PaymentMethodId] = '{drop}';
                    UPDATE [Accounts].[SubCategory] SET [DefaultPaymentMethodId] = '{keep}' WHERE [DefaultPaymentMethodId] = '{drop}';
                    UPDATE [Accounts].[AccountSubCategory] SET [DefaultPaymentMethodId] = '{keep}' WHERE [DefaultPaymentMethodId] = '{drop}';

                    -- accounts linked to both: one link stays (active if either was, the lowest order)
                    UPDATE k SET k.[IsActive] = CASE WHEN k.[IsActive] = 1 OR d.[IsActive] = 1 THEN 1 ELSE 0 END,
                                 k.[Order] = CASE WHEN d.[Order] < k.[Order] THEN d.[Order] ELSE k.[Order] END
                    FROM [Accounts].[AccountPaymentMethod] k
                    JOIN [Accounts].[AccountPaymentMethod] d ON d.[AccountId] = k.[AccountId] AND d.[PaymentMethodId] = '{drop}'
                    WHERE k.[PaymentMethodId] = '{keep}';
                    DELETE d FROM [Accounts].[AccountPaymentMethod] d
                    WHERE d.[PaymentMethodId] = '{drop}'
                      AND EXISTS (SELECT 1 FROM [Accounts].[AccountPaymentMethod] k WHERE k.[AccountId] = d.[AccountId] AND k.[PaymentMethodId] = '{keep}');
                    -- accounts linked only to the one that goes: repoint
                    UPDATE [Accounts].[AccountPaymentMethod] SET [PaymentMethodId] = '{keep}' WHERE [PaymentMethodId] = '{drop}';

                    UPDATE [Accounts].[PaymentMethod] SET [IsDeleted] = 1 WHERE [Id] = '{drop}';
                ");
            }

            // Member names arrive from the Users events; existing members start as 'Membro'.
            migrationBuilder.Sql(@"
                INSERT INTO [Accounts].[MemberProfile] ([UserId], [Name], [Initials], [UpdatedAt])
                SELECT DISTINCT au.[UserId], N'Membro', N'M', SYSUTCDATETIME()
                FROM [Accounts].[AccountUser] au
                WHERE NOT EXISTS (SELECT 1 FROM [Accounts].[MemberProfile] mp WHERE mp.[UserId] = au.[UserId]);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The data steps (kinds, unified templates) are not reverted; the new templates are removed with their links.
            migrationBuilder.Sql(@"
                DELETE FROM [Accounts].[AccountPaymentMethod] WHERE [PaymentMethodId] IN
                    ('3f1c2a8e-5b7d-4e1a-9c6f-0a4b8d2e7f11', '7a9d4c2b-1e6f-4b8a-a3d5-6c0e9f1b2a22', 'c5e8b1f4-9a2d-4c7e-8b6a-2d4f0e3a5b33');
                DELETE FROM [Accounts].[PaymentMethod] WHERE [Id] IN
                    ('3f1c2a8e-5b7d-4e1a-9c6f-0a4b8d2e7f11', '7a9d4c2b-1e6f-4b8a-a3d5-6c0e9f1b2a22', 'c5e8b1f4-9a2d-4c7e-8b6a-2d4f0e3a5b33');
                IF OBJECT_ID(N'[Accounts].[PaymentMethodKindBackfill]') IS NOT NULL DROP TABLE [Accounts].[PaymentMethodKindBackfill];
            ");

            migrationBuilder.DropTable(
                name: "MemberProfile",
                schema: "Accounts");

            migrationBuilder.DropColumn(
                name: "ClosingDay",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "DueDay",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "HolderUserId",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "Kind",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "Limit",
                schema: "Accounts",
                table: "PaymentMethod");

            migrationBuilder.DropColumn(
                name: "Avatar",
                schema: "Accounts",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "Accounts",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "DefaultPaymentMethodId",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "HasDefaultPaymentMethodOverride",
                schema: "Accounts",
                table: "AccountSubCategory");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountPaymentMethod");

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "Accounts",
                table: "AccountPaymentMethod");

            migrationBuilder.DropColumn(
                name: "Avatar",
                schema: "Accounts",
                table: "AccountCategory");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "Accounts",
                table: "AccountCategory");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                schema: "Accounts",
                table: "AccountCategory");
        }
    }
}
