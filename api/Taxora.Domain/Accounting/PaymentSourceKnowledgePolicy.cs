namespace Taxora.Domain.Accounting;

public enum PaymentSourceKind { Unknown, BusinessBank, PrivateBank, MixedBank }
public enum PaymentSourceKnowledgeState { Unresolved, Identified, RequiresReview }
public enum PaymentSourceKnowledgeReason
{
    NoCurrentBankEvidence, StaleOrConflictingEvidence, AmbiguousBankAccount,
    BusinessAccountMappingRequired, PrivateContributionCandidate, PrivateAccountTreatmentRequired,
    MixedAccountTreatmentRequired
}

// A current, confirmed reconciliation link can establish where a payment
// originated. It does not establish a ledger account or permission to post.
public sealed record PaymentSourceObservation(Guid BankAccountId, Guid LinkId, Guid TransactionId,
    int ReviewVersion, string AccountKind, bool CurrentAndFull);

public sealed record PaymentSourceKnowledge(PaymentSourceKnowledgeState State,
    PaymentSourceKind Kind, PaymentSourceKnowledgeReason Reason,
    Guid? BankAccountId = null, Guid? LinkId = null, Guid? TransactionId = null,
    int? ReviewVersion = null, string? SuggestedPaymentAccount = null);

public static class PaymentSourceKnowledgePolicy
{
    public static PaymentSourceKnowledge Assess(string? legalForm, IReadOnlyList<PaymentSourceObservation> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (evidence.Count == 0)
            return new(PaymentSourceKnowledgeState.Unresolved,PaymentSourceKind.Unknown,
                PaymentSourceKnowledgeReason.NoCurrentBankEvidence);
        if (evidence.Any(e=>!e.CurrentAndFull || e.BankAccountId==Guid.Empty || e.LinkId==Guid.Empty ||
            e.TransactionId==Guid.Empty || e.ReviewVersion<=0))
            return new(PaymentSourceKnowledgeState.RequiresReview,PaymentSourceKind.Unknown,
                PaymentSourceKnowledgeReason.StaleOrConflictingEvidence);
        // Multiple active links are not collapsed into a single full settlement.
        if (evidence.Count != 1)
            return new(PaymentSourceKnowledgeState.RequiresReview,PaymentSourceKind.Unknown,
                PaymentSourceKnowledgeReason.AmbiguousBankAccount);
        var source=evidence[0];
        PaymentSourceKnowledge Known(PaymentSourceKind kind,PaymentSourceKnowledgeReason reason,string? suggestion=null) =>
            new(PaymentSourceKnowledgeState.Identified,kind,reason,source.BankAccountId,source.LinkId,
                source.TransactionId,source.ReviewVersion,suggestion);
        return source.AccountKind switch
        {
            "business" => Known(PaymentSourceKind.BusinessBank,PaymentSourceKnowledgeReason.BusinessAccountMappingRequired),
            "private" when legalForm=="sole_proprietorship" =>
                Known(PaymentSourceKind.PrivateBank,PaymentSourceKnowledgeReason.PrivateContributionCandidate,"2018"),
            "private" => Known(PaymentSourceKind.PrivateBank,PaymentSourceKnowledgeReason.PrivateAccountTreatmentRequired),
            "mixed" => Known(PaymentSourceKind.MixedBank,PaymentSourceKnowledgeReason.MixedAccountTreatmentRequired),
            _ => new(PaymentSourceKnowledgeState.RequiresReview,PaymentSourceKind.Unknown,
                PaymentSourceKnowledgeReason.StaleOrConflictingEvidence)
        };
    }
}
