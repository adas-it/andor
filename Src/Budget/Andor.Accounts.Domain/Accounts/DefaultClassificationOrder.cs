namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// The order a new account lists the default categories and subcategories in. The templates have no order column and
/// the database returns them by id, so without this each account would start shuffled.
/// </summary>
public static class DefaultClassificationOrder
{
    private static readonly Guid[] Categories =
    [
        new Guid("6bb017a1-7e65-4d38-a7bb-347e25c656f3"), // financial_income
        new Guid("cc1b00df-79fc-4058-915e-81c9eb2ba76e"), // feeding
        new Guid("271dd7e2-80c9-4d66-94f5-75e74dc90bc8"), // habitation
        new Guid("97487a15-cc62-4452-8743-0492c8bcf70e"), // education
        new Guid("b276a770-4a78-4a2d-aa5f-02ea0f6b9e63"), // communication
        new Guid("4550f2fc-c1aa-4caf-9e93-934e783885ac"), // health
        new Guid("f615eb79-4510-49a1-b695-4602e9010519"), // transport
        new Guid("2a266c4f-ad87-4f77-825b-1945b503a393"), // personal
        new Guid("e863073c-6d4e-47c0-9c3e-bb1e7accd7f0"), // leisure
        new Guid("c7588d95-44a9-4199-95e5-775f5ff2cec2"), // financial_services
    ];

    private static readonly Guid[] SubCategories =
    [
        new Guid("c24acdb1-2897-48cf-bb9e-c5531493817b"), // supermarket
        new Guid("5e211458-23b9-4039-9dc2-276831b4898e"), // fair-greengrocer
        new Guid("355d81b0-e61c-4364-aa02-f1f45083c14c"), // bakery
        new Guid("2a6083f0-46e0-4020-8c11-0574fb233b04"), // food-other
        new Guid("099f8f85-830c-4711-bedf-3f8bcb6e608f"), // rent
        new Guid("1370e6ba-3454-45cd-a8ef-00a514062281"), // gas
        new Guid("d8938ce6-0906-4b44-9576-8cbdec4dae18"), // water
        new Guid("c5dbe44f-a726-4433-8177-c1e09298d73f"), // laundry
        new Guid("ecf967cb-0d8a-4401-8c33-667c2926d8ff"), // electricity
        new Guid("183fff27-adbc-4ca2-9769-03c2d62bf5e2"), // others
        new Guid("cb064858-5fdf-417f-9c0e-926f0cddfa90"), // property-taxes
        new Guid("5a800f23-1de0-41d3-b7fe-f198d7101f5d"), // house-makeover
        new Guid("934831fc-3a1a-4e76-b83f-3eab2a8442b4"), // monthly-payment
        new Guid("bb9db1f0-765b-4c8b-a582-ffc18eecadb1"), // school supplies
        new Guid("a5f40ccb-5d9b-45c3-bd0d-5bcfefe21fde"), // other courses
        new Guid("343c37c6-ffab-4676-9fc9-baa680821907"), // school bus
        new Guid("3a9220f1-b88f-45b0-9f7a-125024734156"), // cell phone
        new Guid("b18efdd9-0471-498c-97a9-117cc7d6f5b1"), // netflix
        new Guid("07d2886b-755e-41f0-bba5-666b758c0a4b"), // internet
        new Guid("3c1da1cc-f42a-4f47-af46-2d047936c303"), // Cable-tv
        new Guid("e324efc4-137b-4de7-b413-193c980a3e84"), // academy
        new Guid("8b953444-b56b-4f7a-a18d-b6172c166c56"), // medicines
        new Guid("cf7689ab-41cd-492f-9a01-fecaa82f4cb2"), // health-insurance
        new Guid("5142df27-edc6-4fe9-8530-a8ef08f13f6a"), // perfumes
        new Guid("ce01c625-c112-43c3-a990-3c157367dae8"), // bath
        new Guid("2b11bc58-655a-4be9-9fd8-225ed2b13bbf"), // others
        new Guid("2a4d6017-1a3b-4d33-9bbd-076b49183260"), // taxi
        new Guid("966f5091-2b89-45a3-b2d8-0f2fe99512e8"), // fuel
        new Guid("ceeb5d7a-17fc-4d5a-9dd2-037381802506"), // parking
        new Guid("969902e0-3052-4d40-abe1-beaf6cc9d5ee"), // safe
        new Guid("8ba87af7-ea9b-4033-b160-ee215e710f8d"), // maintenance
        new Guid("32b4643d-163c-41d4-9bc4-a8b1e2c0eaa1"), // subway
        new Guid("7c49a988-d266-4955-be5e-bb58c5d05318"), // toll
        new Guid("32783b35-b2ba-4f4a-ad74-5082292bdd56"), // vehicle-circulation-tax
        new Guid("d00e7053-4383-4d85-9dce-797d4baa34fb"), // clothing-footwear
        new Guid("8aeb1ed6-d042-49aa-8311-022f09f43e08"), // hairdresser-manicure
        new Guid("d6cfe9d5-a18d-4256-9840-91ae498b27b6"), // manicure
        new Guid("507dc46d-1180-4b91-b49e-3c5c9b771468"), // gifts
        new Guid("8d2f4b6a-3c1e-4f7a-9b5d-2e6c8a1f0b47"), // personal-allowance (Mesada Pessoal)
        new Guid("55cbe641-e644-4b91-8fc1-0c5e4ec07c0a"), // others
        new Guid("f44d9413-5245-4d53-b725-fbba130654b2"), // cinema-theater
        new Guid("8f84ab7a-e2ee-4233-95a3-2554e9aa7a7d"), // books-magazines-cds
        new Guid("e68506a2-f500-48f8-a915-f48026d574f4"), // transportation-costs
        new Guid("f65f4f8f-2558-4bff-a06e-e382937f93f6"), // trips
        new Guid("b46e4020-f460-4070-9e92-e8c9f9774c87"), // restaurants-bars
        new Guid("1b56ca8b-ba30-476f-919d-ec7ba970cc71"), // loans
        new Guid("7f7007ca-2739-440b-89c1-1a8a65a8e95f"), // insurance
        new Guid("b331e327-2950-4271-aeb3-fadad062858f"), // private-pension
        new Guid("603399c7-0960-4063-b595-b8c5289730ef"), // interest-overdraft-check
        new Guid("735e7e23-3cd4-4c06-aee2-2ad7ae5bcef4"), // bank-fees
        new Guid("b66aad18-5f6d-467f-a43b-4383b2fe3015"), // social-security
        new Guid("210212d5-4229-4a29-9501-401a089edb34"), // personal-income-tax
        new Guid("687f3df5-baad-45db-8ba0-a958fbce1913"), // investments
        new Guid("172fcd0d-4f01-4650-8e17-407aca64709d"), // salary-advance
        new Guid("b09fc2ec-380f-4cea-bf1b-fca58ef7b5cc"), // vacation
        new Guid("0a06fd0c-3a7d-4bbd-a553-8d6a5ba1347c"), // 13th-salary
        new Guid("9ca9083f-ed80-40ec-bc33-596a35674455"), // food-allowance
        new Guid("967374c1-9c77-4d22-9b0a-aeea12d4984d"), // extra-income
        new Guid("5b0f6c2e-8a51-4f6e-9d3a-7c1b2e4a9f10"), // cashback-rewards
    ];

    /// <summary>Position of a default category; anything else comes after them.</summary>
    public static int OfCategory(Guid categoryId) => PositionIn(Categories, categoryId);

    public static int OfSubCategory(Guid subCategoryId) => PositionIn(SubCategories, subCategoryId);

    private static int PositionIn(Guid[] order, Guid id)
    {
        var index = Array.IndexOf(order, id);
        return index < 0 ? int.MaxValue : index;
    }
}
