/*
  Moves the movements of the old "(f) Fatura de Cartão de Crédito deste mês" / "(g) … do próximo mês" payment methods
  of ONE account to a credit card (a payment method with Kind = 3 created in the app). MANUAL: review the account, the
  source methods and the target card first. Idempotent: running it again changes nothing more.

  How to run (SQL Server, accounts database):
    1. Create the card in the app (Categorias e Pagamentos › Formas de pagamento › Adicionar cartão).
    2. Fill the three variables below.
    3. Run inside a transaction; check the SELECT at the end; COMMIT or ROLLBACK.

  Spec: specs/categorias-pagamentos/IMPLEMENTACAO.md §6 (out of scope to run automatically).
*/

DECLARE @AccountId uniqueidentifier = '00000000-0000-0000-0000-000000000000';
DECLARE @TargetCardId uniqueidentifier = '00000000-0000-0000-0000-000000000000';
-- the seeded templates; replace with custom ids if the account used its own
DECLARE @Sources TABLE ([Id] uniqueidentifier PRIMARY KEY);
INSERT INTO @Sources VALUES ('b72a24e3-7c5f-4790-9a3b-959ddf3c8315'), ('93cef651-35c5-4486-81e4-a61962695b81');

IF NOT EXISTS (SELECT 1 FROM [Accounts].[PaymentMethod] pm
               JOIN [Accounts].[AccountPaymentMethod] apm ON apm.[PaymentMethodId] = pm.[Id] AND apm.[AccountId] = @AccountId
               WHERE pm.[Id] = @TargetCardId AND pm.[Kind] = 3 AND pm.[IsDeleted] = 0)
    THROW 50001, 'The target is not an active credit card of this account.', 1;

BEGIN TRANSACTION;

UPDATE fm SET fm.[PaymentMethodId] = @TargetCardId
FROM [Accounts].[FinancialMovement] fm
WHERE fm.[AccountId] = @AccountId AND fm.[PaymentMethodId] IN (SELECT [Id] FROM @Sources);

-- subcategory suggestions of the account's own subcategories
UPDATE s SET s.[DefaultPaymentMethodId] = @TargetCardId
FROM [Accounts].[SubCategory] s
WHERE s.[Owner] = @AccountId AND s.[DefaultPaymentMethodId] IN (SELECT [Id] FROM @Sources);

-- hide the old methods for this account (they stay in history)
UPDATE [Accounts].[AccountPaymentMethod] SET [IsActive] = 0
WHERE [AccountId] = @AccountId AND [PaymentMethodId] IN (SELECT [Id] FROM @Sources);

SELECT COUNT(*) AS MovementsNowOnTheCard
FROM [Accounts].[FinancialMovement] WHERE [AccountId] = @AccountId AND [PaymentMethodId] = @TargetCardId;

-- COMMIT TRANSACTION;   -- after checking
-- ROLLBACK TRANSACTION;
