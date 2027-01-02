using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Contracts.Accounts.Responses;

internal sealed record AccountErrorCodes : ApplicationErrorCode
{
    private AccountErrorCodes(int original) : base(original)
    {
    }

    public static readonly AccountErrorCodes NotFound = new(14_000);
    public static readonly AccountErrorCodes AccountValidation = new(14_001);
    public static readonly AccountErrorCodes CurrencyNotFound = new(14_002);
    public static readonly AccountErrorCodes PlanLimitReached = new(16_004);
    public static readonly AccountErrorCodes ConcurrentChange = new(16_005);
    public static readonly AccountErrorCodes NotMember = new(16_006);
    public static readonly AccountErrorCodes SubCategoryNameTaken = new(16_020);
    public static readonly AccountErrorCodes BudgetVersionConflict = new(16_021);
    public static readonly AccountErrorCodes BudgetSubCategoryNotInAccount = new(16_022);
    public static readonly AccountErrorCodes BudgetDuplicateSubCategory = new(16_023);
    public static readonly AccountErrorCodes BudgetInvalidAmounts = new(16_024);
    public static readonly AccountErrorCodes BudgetYearOutOfRange = new(16_025);
    public static readonly AccountErrorCodes BudgetAreasTotalNot100 = new(16_026);
    public static readonly AccountErrorCodes BudgetAreasDuplicateSubCategory = new(16_027);
    public static readonly AccountErrorCodes BudgetAreasDefaultRequired = new(16_028);
    public static readonly AccountErrorCodes BudgetAreasInvalid = new(16_029);
    public static readonly AccountErrorCodes SubCategoryLimitReached = new(16_030);
    public static readonly AccountErrorCodes CategoryNameTaken = new(16_031);
    public static readonly AccountErrorCodes PaymentMethodNameTaken = new(16_032);
    public static readonly AccountErrorCodes TemplateCannotBeDeleted = new(16_033);
    public static readonly AccountErrorCodes HasMovements = new(16_034);
    public static readonly AccountErrorCodes PaymentMethodLocked = new(16_035);
    public static readonly AccountErrorCodes HolderNotMember = new(16_036);
    public static readonly AccountErrorCodes PaymentMethodKindNotAllowed = new(16_037);
    public static readonly AccountErrorCodes SubCategoryTypeMismatch = new(16_038);
    public static readonly AccountErrorCodes CategoryNotFound = new(16_039);
    public static readonly AccountErrorCodes SubCategoryNotFound = new(16_040);
    public static readonly AccountErrorCodes PaymentMethodNotFound = new(16_041);
    public static readonly AccountErrorCodes InvalidVisuals = new(16_042);
    public static readonly AccountErrorCodes InvalidCardFields = new(16_043);
    public static readonly AccountErrorCodes PaymentMethodNotUsable = new(16_044);
    public static readonly AccountErrorCodes MovementNameRequired = new(16_050);
    public static readonly AccountErrorCodes MovementCategoryOrLines = new(16_051);
    public static readonly AccountErrorCodes MovementLinesMustAddUp = new(16_052);
    public static readonly AccountErrorCodes MovementLinesMixTypes = new(16_053);
    public static readonly AccountErrorCodes MovementInvoiceRequired = new(16_054);
    public static readonly AccountErrorCodes MovementInvoicePaymentShape = new(16_055);
    public static readonly AccountErrorCodes MovementPaymentMethodInactive = new(16_056);
    public static readonly AccountErrorCodes MovementInvalidInstallment = new(16_057);
    public static readonly AccountErrorCodes MovementRestoreWindowOver = new(16_058);
    public static readonly AccountErrorCodes MovementNotDeleted = new(16_059);
    public static readonly AccountErrorCodes MovementNotRevertable = new(16_060);
    public static readonly AccountErrorCodes AttachmentInvalid = new(16_061);
    public static readonly AccountErrorCodes AttachmentQuota = new(16_062);
    public static readonly AccountErrorCodes MovementNotFound = new(16_063);
    public static readonly AccountErrorCodes MovementInvalidValue = new(16_064);
    public static readonly AccountErrorCodes AttachmentNotFound = new(16_065);
    public static readonly AccountErrorCodes AiFileInvalid = new(16_066);
    public static readonly AccountErrorCodes AiTooManyPages = new(16_067);
    public static readonly AccountErrorCodes AiQuota = new(16_068);
    public static readonly AccountErrorCodes AiNotConfigured = new(16_069);
    public static readonly AccountErrorCodes AiUnavailable = new(16_070);
    public static readonly AccountErrorCodes AiUnreadable = new(16_071);
    public static readonly AccountErrorCodes AiDraftNotFound = new(16_072);
    public static readonly AccountErrorCodes RecurrenceNotFound = new(16_073);
    public static readonly AccountErrorCodes TransferCardRequired = new(16_074);
    public static readonly AccountErrorCodes TransferShape = new(16_075);
    public static readonly AccountErrorCodes TransferDateInFuture = new(16_076);
    public static readonly AccountErrorCodes TransferTypeImmutable = new(16_077);
    public static readonly AccountErrorCodes TransferFeeInvalid = new(16_078);
    public static readonly AccountErrorCodes TransferFeeSubCategoryUnavailable = new(16_079);
    public static readonly AccountErrorCodes TransferParentInvalid = new(16_107);
    public static readonly AccountErrorCodes ImportFileInvalid = new(16_080);
    public static readonly AccountErrorCodes ImportFileTooLarge = new(16_081);
    public static readonly AccountErrorCodes ImportTooManyRows = new(16_082);
    public static readonly AccountErrorCodes ImportMissingColumns = new(16_083);
    public static readonly AccountErrorCodes ImportFileCorrupted = new(16_084);
    public static readonly AccountErrorCodes ImportRowsInvalid = new(16_085);
    public static readonly AccountErrorCodes ImportIdempotencyKeyRequired = new(16_086);
    public static readonly AccountErrorCodes HistoryLocked = new(16_100);
    public static readonly AccountErrorCodes ExportThrottled = new(16_101);
    public static readonly AccountErrorCodes UpgradeRequestBySelf = new(16_102);
    public static readonly AccountErrorCodes InvalidStatus = new(16_103);
    public static readonly AccountErrorCodes InvalidStatementAmount = new(16_104);
    public static readonly AccountErrorCodes InviteExistingMember = new(16_105);
    public static readonly AccountErrorCodes BillingOwnerCannotLeave = new(16_190);
    public static readonly AccountErrorCodes PaysForOtherMembers = new(16_191);
    public static readonly AccountErrorCodes InvalidOpeningBalance = new(16_193);
    public static readonly AccountErrorCodes MovementInvalidDiscount = new(16_194);
    public static readonly AccountErrorCodes MovementDiscountOnlyOnExpense = new(16_195);
    public static readonly AccountErrorCodes TransferFeeFollowsAdvance = new(16_196);
    public static readonly AccountErrorCodes AdvanceInInstallmentsIsFixed = new(16_197);
    public static readonly AccountErrorCodes SplitPaymentIsFixed = new(16_198);
    public static readonly AccountErrorCodes InvalidSplitPayment = new(16_199);
    public static readonly AccountErrorCodes MovementInvalidCardCredit = new(16_200);
    public static readonly AccountErrorCodes InvalidPeriod = new(16_201);
    public static readonly AccountErrorCodes MovementOutsidePeriod = new(16_202);
    public static readonly AccountErrorCodes MovementEditedInApp = new(16_203);
    public static readonly AccountErrorCodes MovementOneInstallmentAtATime = new(16_204);
    public static readonly AccountErrorCodes MovementCategoryTypeMismatch = new(16_205);
    public static readonly AccountErrorCodes AssistantSessionNotFound = new(16_206);
    public static readonly AccountErrorCodes AiNoCredits = new(16_207);
    public static readonly AccountErrorCodes DocumentReadingNotFound = new(16_208);
    public static readonly AccountErrorCodes DocumentIsAnother = new(16_209);
    public static readonly AccountErrorCodes MovementProposalChanged = new(16_210);
    public static readonly AccountErrorCodes MovementProposalIncomplete = new(16_211);
    public static readonly AccountErrorCodes DocumentRuleInvalid = new(16_212);
    public static readonly AccountErrorCodes DocumentRuleNotFound = new(16_213);
    public static readonly AccountErrorCodes DocumentRulesFull = new(16_214);
    public static readonly AccountErrorCodes HasTrashedMovements = new(16_215);
    public static readonly AccountErrorCodes RepeatRuleInvalid = new(16_216);
    public static readonly AccountErrorCodes RepeatPayslipMonthlyOnly = new(16_217);
    public static readonly AccountErrorCodes PayslipNeedsIncome = new(16_218);
    public static readonly AccountErrorCodes DeactivationRefused = new(16_192);
    public static readonly AccountErrorCodes InviteAlreadyExists = new(16_106);
    public static readonly AccountErrorCodes InviteExpired = new(16_112);
    public static readonly AccountErrorCodes InviteTokenInvalid = new(16_113);
    public static readonly AccountErrorCodes InviteTokenExpired = new(16_114);
    public static readonly AccountErrorCodes InviteTokenUsed = new(16_115);
    public static readonly AccountErrorCodes InviteNotFound = new(16_116);
    public static readonly AccountErrorCodes InviteNotForUser = new(16_117);
}

public record AccountErrors
{
    public static ErrorModel AccountNotFound() => new(AccountErrorCodes.NotFound, "Account Not Found.");
    public static ErrorModel AccountValidation() => new(AccountErrorCodes.AccountValidation, "Account Validation.");
    public static ErrorModel CurrencyNotFound() => new(AccountErrorCodes.CurrencyNotFound, "Currency Not Found.");

    /// <summary>The plan of the budget's billing owner does not allow one more; the inner message names the limit.</summary>
    public static ErrorModel PlanLimitReached() => new(AccountErrorCodes.PlanLimitReached, "Plan limit reached.");

    public static ErrorModel ConcurrentChange() => new(AccountErrorCodes.ConcurrentChange, "Changed by another request. Try again.");

    public static ErrorModel BillingOwnerCannotLeave() => new(AccountErrorCodes.BillingOwnerCannotLeave, "The person whose plan pays this account cannot leave or be removed.");
    public static ErrorModel PaysForOtherMembers() => new(AccountErrorCodes.PaysForOtherMembers, "Your plan pays an account that other people use. Remove them or delete the account first.");
    public static ErrorModel DeactivationRefused() => new(AccountErrorCodes.DeactivationRefused, "Your user could not be deactivated.");
    public static ErrorModel InvalidOpeningBalance() => new(AccountErrorCodes.InvalidOpeningBalance, "The opening balance is out of range.");
    public static ErrorModel NotMember() => new(AccountErrorCodes.NotMember, "User is not a member of this account.");

    public static ErrorModel InviteExistingMember() => new(AccountErrorCodes.InviteExistingMember, "This person is already a member of the account.");

    public static ErrorModel InviteAlreadyExists() => new(AccountErrorCodes.InviteAlreadyExists, "There is already a pending invite for this person.");

    /// <summary>Accepting an invite whose 7 days are over: the inviter can resend it.</summary>
    public static ErrorModel InviteExpired() => new(AccountErrorCodes.InviteExpired, "The invite has expired. Ask for a new one.");

    /// <summary>The invite link's token is unknown, or its invite was declined or cancelled.</summary>
    public static ErrorModel InviteTokenInvalid() => new(AccountErrorCodes.InviteTokenInvalid, "The invite link is not valid.");

    public static ErrorModel InviteTokenExpired() => new(AccountErrorCodes.InviteTokenExpired, "The invite link has expired. Ask for a new one.");

    public static ErrorModel InviteTokenUsed() => new(AccountErrorCodes.InviteTokenUsed, "The invite was already accepted.");

    /// <summary>No such invite, or it is no longer open (accepted, declined or cancelled).</summary>
    public static ErrorModel InviteNotFound() => new(AccountErrorCodes.InviteNotFound, "Invite not found.");

    /// <summary>Answering an invite addressed to another e-mail or user than the signed-in one.</summary>
    public static ErrorModel InviteNotForUser() => new(AccountErrorCodes.InviteNotForUser, "This invite was sent to another e-mail.");

    public static ErrorModel SubCategoryNameTaken() => new(AccountErrorCodes.SubCategoryNameTaken, "This category already has a subcategory with this name.");

    /// <summary>Someone saved the budget after it was loaded: the client offers to reload it.</summary>
    public static ErrorModel BudgetVersionConflict() => new(AccountErrorCodes.BudgetVersionConflict, "The budget was saved by someone else.");

    public static ErrorModel BudgetSubCategoryNotInAccount() => new(AccountErrorCodes.BudgetSubCategoryNotInAccount, "A budget line is not a subcategory of this account.");

    public static ErrorModel BudgetDuplicateSubCategory() => new(AccountErrorCodes.BudgetDuplicateSubCategory, "A subcategory appears more than once.");

    public static ErrorModel BudgetInvalidAmounts() => new(AccountErrorCodes.BudgetInvalidAmounts, "Each line needs 12 amounts, zero or positive, with at most 2 decimal places.");

    public static ErrorModel BudgetYearOutOfRange() => new(AccountErrorCodes.BudgetYearOutOfRange, "This year cannot be planned.");

    public static ErrorModel BudgetAreasTotalNot100() => new(AccountErrorCodes.BudgetAreasTotalNot100, "The percents of the areas must add up to 100.");

    public static ErrorModel BudgetAreasDuplicateSubCategory() => new(AccountErrorCodes.BudgetAreasDuplicateSubCategory, "A subcategory can be in only one area.");

    public static ErrorModel BudgetAreasDefaultRequired() => new(AccountErrorCodes.BudgetAreasDefaultRequired, "The default area is required and cannot be removed.");

    public static ErrorModel BudgetAreasInvalid() => new(AccountErrorCodes.BudgetAreasInvalid, "An area is invalid.");

    public static ErrorModel SubCategoryLimitReached() => new(AccountErrorCodes.SubCategoryLimitReached, "A category can have up to 20 subcategories.");
    public static ErrorModel CategoryNameTaken() => new(AccountErrorCodes.CategoryNameTaken, "There is already a category of this type with this name.");
    public static ErrorModel PaymentMethodNameTaken() => new(AccountErrorCodes.PaymentMethodNameTaken, "There is already a payment method with this name.");
    public static ErrorModel TemplateCannotBeDeleted() => new(AccountErrorCodes.TemplateCannotBeDeleted, "System items cannot be deleted.");

    /// <summary>The inner message is the number of movements.</summary>
    public static ErrorModel HasMovements() => new(AccountErrorCodes.HasMovements, "Used by movements.");

    /// <summary>The inner message is the number of movements in the trash; the delete goes ahead with <c>discardTrashed=true</c>.</summary>
    public static ErrorModel HasTrashedMovements() => new(AccountErrorCodes.HasTrashedMovements, "Used by movements in the trash.");
    public static ErrorModel InvalidPeriod() => new(AccountErrorCodes.InvalidPeriod, "The period must end in or after the month it starts.");
    public static ErrorModel MovementOutsidePeriod() => new(AccountErrorCodes.MovementOutsidePeriod, "The category or payment method is not used in the month of the movement.");
    public static ErrorModel PaymentMethodLocked() => new(AccountErrorCodes.PaymentMethodLocked, "This system payment method cannot be changed.");
    public static ErrorModel HolderNotMember() => new(AccountErrorCodes.HolderNotMember, "The card holder must be a member of the account.");
    public static ErrorModel PaymentMethodKindNotAllowed() => new(AccountErrorCodes.PaymentMethodKindNotAllowed, "This kind of payment method cannot be created here.");
    public static ErrorModel SubCategoryTypeMismatch() => new(AccountErrorCodes.SubCategoryTypeMismatch, "A subcategory can only move to a category of the same type.");
    public static ErrorModel CategoryNotFound() => new(AccountErrorCodes.CategoryNotFound, "Category not found.");
    public static ErrorModel SubCategoryNotFound() => new(AccountErrorCodes.SubCategoryNotFound, "Subcategory not found.");
    public static ErrorModel PaymentMethodNotFound() => new(AccountErrorCodes.PaymentMethodNotFound, "Payment method not found.");
    public static ErrorModel InvalidVisuals() => new(AccountErrorCodes.InvalidVisuals, "Unknown icon or color.");
    public static ErrorModel InvalidCardFields() => new(AccountErrorCodes.InvalidCardFields, "Closing and due days must be 1–31 and the limit ≥ 0.");
    public static ErrorModel MovementNameRequired() => new(AccountErrorCodes.MovementNameRequired, "The movement needs a name (up to 120 characters).");
    public static ErrorModel MovementCategoryOrLines() => new(AccountErrorCodes.MovementCategoryOrLines, "Either one subcategory or 2 to 20 lines.");
    public static ErrorModel MovementLinesMustAddUp() => new(AccountErrorCodes.MovementLinesMustAddUp, "The lines must add up to the value.");
    public static ErrorModel MovementLinesMixTypes() => new(AccountErrorCodes.MovementLinesMixTypes, "All lines must be of the same type.");
    public static ErrorModel MovementInvoiceRequired() => new(AccountErrorCodes.MovementInvoiceRequired, "A card purchase needs its invoice.");
    public static ErrorModel MovementInvoicePaymentShape() => new(AccountErrorCodes.MovementInvoicePaymentShape, "An invoice payment needs the card and the month, and no category.");
    public static ErrorModel MovementPaymentMethodInactive() => new(AccountErrorCodes.MovementPaymentMethodInactive, "This payment method is deactivated.");
    public static ErrorModel MovementInvalidDiscount() => new(AccountErrorCodes.MovementInvalidDiscount, "Invalid discount.");
    public static ErrorModel MovementInvalidCardCredit() => new(AccountErrorCodes.MovementInvalidCardCredit, "Invalid card credit.");
    public static ErrorModel MovementDiscountOnlyOnExpense() => new(AccountErrorCodes.MovementDiscountOnlyOnExpense, "Only an expense can have a discount.");
    public static ErrorModel MovementInvalidInstallment() => new(AccountErrorCodes.MovementInvalidInstallment, "Invalid installment.");
    public static ErrorModel MovementEditedInApp() => new(AccountErrorCodes.MovementEditedInApp,
        "Transfers, fees, purchases paid with more than one method and split categories are edited in the app.");
    public static ErrorModel MovementOneInstallmentAtATime() => new(AccountErrorCodes.MovementOneInstallmentAtATime,
        "Value and date change one installment at a time.");
    public static ErrorModel MovementCategoryTypeMismatch() => new(AccountErrorCodes.MovementCategoryTypeMismatch,
        "The category must be of the same type as the movement (expense or income).");
    public static ErrorModel MovementRestoreWindowOver() => new(AccountErrorCodes.MovementRestoreWindowOver, "Deleted movements can be restored for 30 days.");
    public static ErrorModel MovementNotDeleted() => new(AccountErrorCodes.MovementNotDeleted, "The movement is not in the trash.");
    public static ErrorModel MovementNotRevertable() => new(AccountErrorCodes.MovementNotRevertable, "Only the latest edit can be restored, once.");
    public static ErrorModel AttachmentInvalid() => new(AccountErrorCodes.AttachmentInvalid, "Send a JPG, PNG, HEIC or PDF of up to 10 MB.");
    public static ErrorModel AttachmentQuota() => new(AccountErrorCodes.AttachmentQuota, "The attachments storage of the plan is full.");

    /// <summary>Spec avisos-limite §1c: <c>innerMessage</c> carries <c>{"usedMb":..,"limitMb":..,"fileMb":..}</c> for the dialog.</summary>
    public static ErrorModel AttachmentQuota(decimal usedMb, long limitMb, decimal fileMb)
        => new(AccountErrorCodes.AttachmentQuota, "The attachments storage of the plan is full.",
            System.Text.Json.JsonSerializer.Serialize(new { usedMb, limitMb, fileMb }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
    public static ErrorModel MovementNotFound() => new(AccountErrorCodes.MovementNotFound, "Movement not found.");
    public static ErrorModel MovementInvalidValue() => new(AccountErrorCodes.MovementInvalidValue, "The value must be greater than zero, with 2 decimal places.");
    public static ErrorModel AttachmentNotFound() => new(AccountErrorCodes.AttachmentNotFound, "Attachment not found.");
    public static ErrorModel AiFileInvalid() => new(AccountErrorCodes.AiFileInvalid, "Send a PDF, JPG, PNG or WEBP of up to 10 MB.");
    public static ErrorModel AiTooManyPages() => new(AccountErrorCodes.AiTooManyPages, "Send only the pages of the bill (up to 10).");
    public static ErrorModel AiQuota(long limit) => new(AccountErrorCodes.AiQuota, $"You used the {limit} imports of this month.");
    /// <summary>The date is also alone in the inner message, for the app to write it its own way.</summary>
    public static ErrorModel AiNoCredits(DateOnly renewsOn) => new(AccountErrorCodes.AiNoCredits,
        $"You used the AI credits of this month; they renew on {renewsOn:yyyy-MM-dd}.", renewsOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    public static ErrorModel DocumentReadingNotFound() => new(AccountErrorCodes.DocumentReadingNotFound, "The reading of this document no longer exists; send the file again.");
    public static ErrorModel DocumentIsAnother() => new(AccountErrorCodes.DocumentIsAnother, "This is not the file that was read.");
    public static ErrorModel MovementProposalChanged() => new(AccountErrorCodes.MovementProposalChanged, "This proposal was replaced by a newer one.");
    public static ErrorModel MovementProposalIncomplete() => new(AccountErrorCodes.MovementProposalIncomplete, "The proposal still misses something and cannot be saved.");
    public static ErrorModel DocumentRuleInvalid(string reason) => new(AccountErrorCodes.DocumentRuleInvalid, reason);
    public static ErrorModel DocumentRuleNotFound() => new(AccountErrorCodes.DocumentRuleNotFound, "This rule no longer exists.");
    public static ErrorModel DocumentRulesFull(int max) => new(AccountErrorCodes.DocumentRulesFull, $"An account keeps up to {max} rules; delete one first.");
    public static ErrorModel AiNotConfigured() => new(AccountErrorCodes.AiNotConfigured, "AI import is not configured.");
    public static ErrorModel AiUnavailable() => new(AccountErrorCodes.AiUnavailable, "Could not read it now; try again or fill it in by hand.");
    public static ErrorModel AiUnreadable() => new(AccountErrorCodes.AiUnreadable, "No value or date found in this file.");
    public static ErrorModel ImportFileInvalid() => new(AccountErrorCodes.ImportFileInvalid, "Send a .xlsx or .csv file (macros are not accepted).");
    public static ErrorModel ImportFileTooLarge() => new(AccountErrorCodes.ImportFileTooLarge, "The file is larger than 5 MB.");
    public static ErrorModel ImportTooManyRows() => new(AccountErrorCodes.ImportTooManyRows, "Up to 500 rows per file.");
    public static ErrorModel ImportMissingColumns(IEnumerable<string> columns) => new(AccountErrorCodes.ImportMissingColumns, "Missing columns: " + string.Join(", ", columns));
    public static ErrorModel ImportFileCorrupted() => new(AccountErrorCodes.ImportFileCorrupted, "The file could not be read.");
    public static ErrorModel ImportRowsInvalid(int count) => new(AccountErrorCodes.ImportRowsInvalid, $"{count} row(s) are invalid; nothing was imported.");
    public static ErrorModel ImportIdempotencyKeyRequired() => new(AccountErrorCodes.ImportIdempotencyKeyRequired, "The Idempotency-Key header is required.");
    public static ErrorModel RecurrenceNotFound() => new(AccountErrorCodes.RecurrenceNotFound, "Recurring movement not found.");
    public static ErrorModel TransferCardRequired() => new(AccountErrorCodes.TransferCardRequired, "A card cash advance needs an active credit card.");
    public static ErrorModel TransferShape() => new(AccountErrorCodes.TransferShape, "A transfer needs its kind, and has no category, lines, installments or recurrence.");
    public static ErrorModel TransferDateInFuture() => new(AccountErrorCodes.TransferDateInFuture, "A transfer cannot be dated after today.");
    public static ErrorModel TransferTypeImmutable() => new(AccountErrorCodes.TransferTypeImmutable, "The type of a movement does not change; delete it and add it again.");
    public static ErrorModel TransferFeeInvalid() => new(AccountErrorCodes.TransferFeeInvalid, "The fee is only for a card cash advance, with a value greater than zero.");
    public static ErrorModel TransferFeeSubCategoryUnavailable() => new(AccountErrorCodes.TransferFeeSubCategoryUnavailable, "The account has no bank fees subcategory for the fee.");
    public static ErrorModel TransferFeeFollowsAdvance() => new(AccountErrorCodes.TransferFeeFollowsAdvance, "The date, card and invoice of a fee are the ones of its cash advance.");
    public static ErrorModel RepeatRuleInvalid() => new(AccountErrorCodes.RepeatRuleInvalid, "Invalid repetition rule.");
    public static ErrorModel RepeatPayslipMonthlyOnly() => new(AccountErrorCodes.RepeatPayslipMonthlyOnly, "A payslip can only repeat every month on the same day.");
    public static ErrorModel PayslipNeedsIncome() => new(AccountErrorCodes.PayslipNeedsIncome, "A payslip needs at least one income.");

    public static ErrorModel SplitPaymentIsFixed() => new(AccountErrorCodes.SplitPaymentIsFixed, "A purchase paid with more than one method does not change: delete it and record it again.");
    public static ErrorModel InvalidSplitPayment() => new(AccountErrorCodes.InvalidSplitPayment, "A split payment is a single realized expense of 2 or 3 different methods whose values add up to the total.");
    public static ErrorModel AdvanceInInstallmentsIsFixed() => new(AccountErrorCodes.AdvanceInInstallmentsIsFixed, "The card of a cash advance in installments cannot change.");
    public static ErrorModel TransferParentInvalid() => new(AccountErrorCodes.TransferParentInvalid, "The fee must belong to a card cash advance without a fee.");
    public static ErrorModel HistoryLocked() => new(AccountErrorCodes.HistoryLocked, "This period is out of the plan's history.");
    public static ErrorModel ExportThrottled() => new(AccountErrorCodes.ExportThrottled, "One export per account every 10 minutes.");
    public static ErrorModel UpgradeRequestBySelf() => new(AccountErrorCodes.UpgradeRequestBySelf, "The billing owner cannot ask themselves.");
    public static ErrorModel InvalidStatus() => new(AccountErrorCodes.InvalidStatus, "Status must be realized or planned.");
    public static ErrorModel InvalidStatementAmount() => new(AccountErrorCodes.InvalidStatementAmount, "Use an amount of zero or more, with 2 decimals.");
    public static ErrorModel AssistantSessionNotFound() => new(AccountErrorCodes.AssistantSessionNotFound, "That conversation no longer exists; start a new one.");
    public static ErrorModel AiDraftNotFound() => new(AccountErrorCodes.AiDraftNotFound, "The import expired; import the file again.");

    public static ErrorModel PaymentMethodNotUsable() => new(AccountErrorCodes.PaymentMethodNotUsable, "The payment method is not active in this account.");
}
