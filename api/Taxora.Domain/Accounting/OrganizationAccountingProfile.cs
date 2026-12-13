namespace Taxora.Domain.Accounting;

public enum AccountingMethod { Unknown = 0, Cash = 1, Invoice = 2 }
public enum VatRegistration { Unknown = 0, Registered = 1, NotRegistered = 2 }
public enum VatReportingPeriod { Unknown = 0, Monthly = 1, Quarterly = 2, Yearly = 3 }

// Owner-attested configuration for one calendar fiscal year. It is not proof
// of registration at Skatteverket. No default treatment for individual expenses.
public sealed record OrganizationAccountingSettings(AccountingMethod Method,
    VatRegistration VatRegistration, VatReportingPeriod VatPeriod)
{
    public bool IsValid => Enum.IsDefined(Method) && Enum.IsDefined(VatRegistration) &&
        Enum.IsDefined(VatPeriod) &&
        (VatRegistration == global::Taxora.Domain.Accounting.VatRegistration.Registered ||
            VatPeriod == VatReportingPeriod.Unknown);
}

public sealed record OrganizationAccountingProfile(Guid Id, Guid OrganizationId, Guid FiscalYearId,
    int FiscalYear, int Version, OrganizationAccountingSettings Settings,
    Guid AttestedBy, DateTimeOffset AttestedAt)
{
    // Only the method is a reusable treatment fact today. VAT registration
    // and reporting frequency do not establish deductibility on a receipt.
    public VerifiedCashExpenseTreatmentFacts? MethodEvidence(CashExpenseTreatmentContext context)
    {
        if (Id == Guid.Empty || AttestedBy == Guid.Empty || AttestedAt == default ||
            Version <= 0 || !Settings.IsValid ||
            context.OrganizationId != OrganizationId || context.FiscalYearId != FiscalYearId ||
            context.PaymentDate.Year != FiscalYear || Settings.Method == AccountingMethod.Unknown)
            return null;
        return new(context, Id, CashMethod: Settings.Method == AccountingMethod.Cash);
    }
}
