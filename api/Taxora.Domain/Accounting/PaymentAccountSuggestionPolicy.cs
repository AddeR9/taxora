namespace Taxora.Domain.Accounting;

public enum PaymentAccountSuggestionState { Unknown, Suggested, NeedsMapping, Ambiguous, Unsupported, Mapped }
public enum PaymentAccountSuggestionReason
{
    NoPaymentSource, UnverifiedBankLink, MultipleOrPartialPayments, BankAccountClassification,
    MultipleBusinessAccounts, MixedAccount, UnsupportedLegalForm, UnsupportedAccountKind, ConfiguredMapping, MissingMapping
}

// A suggestion is intentionally not VerifiedCashExpenseTreatmentFacts. The
// import account kind is owner-declared, not proof of account ownership or
// a configured ledger account. Never feed these suggestions into the writer.
public sealed record PaymentAccountSuggestion(PaymentAccountSuggestionState State,
    PaymentAccountSuggestionReason Reason, string? SuggestedAccount = null,
    Guid? BankAccountId = null, Guid? BankLinkId = null, Guid? BankTransactionId = null, Guid? MappingId = null);

public static class PaymentAccountSuggestionPolicy
{
    public static PaymentAccountSuggestion FromMatchedBankAccount(string? kind, string? legalForm,
        int businessAccountCount, Guid accountId, Guid linkId, Guid transactionId,
        BankLedgerMapping? mapping = null)
    {
        if (accountId == Guid.Empty || linkId == Guid.Empty || transactionId == Guid.Empty)
            return new(PaymentAccountSuggestionState.Unknown,PaymentAccountSuggestionReason.UnverifiedBankLink);

        PaymentAccountSuggestion Result(PaymentAccountSuggestionState state,PaymentAccountSuggestionReason reason,
            string? account = null) => new(state,reason,account,accountId,linkId,transactionId);

        return kind switch
        {
            "business" when mapping is not null && mapping.BankAccountId == accountId &&
                BankLedgerMapping.IsSupportedAccount(mapping.LedgerAccount) =>
                Result(PaymentAccountSuggestionState.Mapped,PaymentAccountSuggestionReason.ConfiguredMapping,
                    mapping.LedgerAccount) with { MappingId = mapping.Id },
            "business" => Result(PaymentAccountSuggestionState.NeedsMapping,
                businessAccountCount > 1 ? PaymentAccountSuggestionReason.MultipleBusinessAccounts :
                    PaymentAccountSuggestionReason.MissingMapping),
            "private" when legalForm == "sole_proprietorship" => Result(PaymentAccountSuggestionState.Suggested,
                PaymentAccountSuggestionReason.BankAccountClassification,"2018"),
            "private" => Result(PaymentAccountSuggestionState.Unsupported,PaymentAccountSuggestionReason.UnsupportedLegalForm),
            "mixed" => Result(PaymentAccountSuggestionState.Ambiguous,PaymentAccountSuggestionReason.MixedAccount),
            _ => Result(PaymentAccountSuggestionState.Unsupported,PaymentAccountSuggestionReason.UnsupportedAccountKind)
        };
    }
}
