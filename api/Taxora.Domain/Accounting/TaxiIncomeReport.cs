using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum TaxiIncomeProvider { Akarnet, Uber, Bolt }
public enum TaxiIncomeReportError { None, InvalidOrigin, UnsupportedProvider, InvalidPeriod, UnsupportedCurrency, InvalidAmounts, MissingParserVersion }

// Report identity and immutable source identity/revision are separate.
// For Åkarnet: MonthlyReport.Id and SourceDocument.Id.
// For platform documents: AccountingDocument.Id and its exact Revision.
// The adapter must independently verify tenant scope and source provenance.
public sealed record TaxiIncomeReportOrigin(Guid OrganizationId, Guid ReportId, Guid SourceRevision);

public sealed record TaxiIncomeReportAmounts(decimal GrossFare, decimal ReportedFareVat,
    decimal? FareNet = null, decimal? ReportedFareTotal = null, decimal? Tips = null,
    decimal? Incentives = null, decimal? OtherIncome = null, decimal? PlatformFee = null,
    decimal? ReportedPlatformVat = null, decimal? BomGross = null);

// An immutable snapshot of reported facts, not a confirmed payment, taxable
// basis, complete month, proof of distinct sales, or authorization to post.
public sealed class TaxiIncomeReport
{
    public TaxiIncomeReportOrigin Origin { get; }
    public TaxiIncomeProvider Provider { get; }
    public DateOnly Month { get; }
    public string SourceVersion { get; }
    public TaxiIncomeReportAmounts Amounts { get; }

    internal TaxiIncomeReport(TaxiIncomeReportOrigin origin, TaxiIncomeProvider provider,
        DateOnly month, string sourceVersion, TaxiIncomeReportAmounts amounts)
    {
        Origin = origin;
        Provider = provider;
        Month = month;
        SourceVersion = sourceVersion;
        Amounts = amounts;
    }
}

public sealed record TaxiIncomeReportResult(TaxiIncomeReportError Error, TaxiIncomeReport? Report = null);

// Deliberately separate report interpretation from settlement recognition.
// Never derive payment date, net payout, VAT treatment or coverage from these amounts.
public static class TaxiIncomeReportPolicy
{
    public const string RuleVersion = "taxi-income-report-v1";

    public static TaxiIncomeReportResult FromAkarnet(TaxiIncomeReportOrigin origin,
        DateOnly month, decimal paidGross, decimal paidNet, decimal paidVat, decimal bomGross)
    {
        if (!ValidOrigin(origin)) return Fail(TaxiIncomeReportError.InvalidOrigin);
        if (!ValidMonth(month)) return Fail(TaxiIncomeReportError.InvalidPeriod);
        if (!ValidMoney(paidGross) || !ValidMoney(paidNet) || !ValidMoney(paidVat) ||
            !ValidMoney(bomGross) || paidNet + paidVat != paidGross)
            return Fail(TaxiIncomeReportError.InvalidAmounts);

        // BOM is separate from paid fare. Even a verified zero report does not
        // establish that no other income exists in the same period.
        return Success(origin, TaxiIncomeProvider.Akarnet, month, RuleVersion,
            new(paidGross, paidVat, FareNet: paidNet, BomGross: bomGross));
    }

    public static TaxiIncomeReportResult FromPlatform(TaxiIncomeReportOrigin origin,
        IncomeStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (!ValidOrigin(origin)) return Fail(TaxiIncomeReportError.InvalidOrigin);
        TaxiIncomeProvider provider;
        if (string.Equals(statement.Source, "uber", StringComparison.OrdinalIgnoreCase))
            provider = TaxiIncomeProvider.Uber;
        else if (string.Equals(statement.Source, "bolt", StringComparison.OrdinalIgnoreCase))
            provider = TaxiIncomeProvider.Bolt;
        else return Fail(TaxiIncomeReportError.UnsupportedProvider);

        var month = statement.PeriodStart;
        if (!ValidMonth(month) || statement.PeriodEnd !=
            new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month)))
            return Fail(TaxiIncomeReportError.InvalidPeriod);
        if (statement.Currency != "SEK") return Fail(TaxiIncomeReportError.UnsupportedCurrency);
        if (string.IsNullOrWhiteSpace(statement.ParserVersion))
            return Fail(TaxiIncomeReportError.MissingParserVersion);

        decimal?[] values = [statement.GrossFare, statement.ReportedVat,
            statement.ReportedFareTotal, statement.Tips, statement.Incentives,
            statement.OtherIncome, statement.PlatformFee, statement.ReportedPlatformVat];
        if (values.Any(value => value.HasValue && !ValidMoney(value.Value)))
            return Fail(TaxiIncomeReportError.InvalidAmounts);

        // Preserve the reported components; their tax basis and inclusion
        // relationships are provider-specific. Null never becomes zero.
        return Success(origin, provider, month, statement.ParserVersion,
            new(statement.GrossFare, statement.ReportedVat,
                ReportedFareTotal: statement.ReportedFareTotal, Tips: statement.Tips,
                Incentives: statement.Incentives, OtherIncome: statement.OtherIncome,
                PlatformFee: statement.PlatformFee, ReportedPlatformVat: statement.ReportedPlatformVat));
    }

    private static bool ValidOrigin(TaxiIncomeReportOrigin? origin) =>
        origin is not null && origin.OrganizationId != Guid.Empty &&
        origin.ReportId != Guid.Empty && origin.SourceRevision != Guid.Empty;

    private static bool ValidMonth(DateOnly month) => month != default && month.Day == 1;
    private static bool ValidMoney(decimal value) => ExpensePostingPolicy.IsValidMoney(value);
    private static TaxiIncomeReportResult Fail(TaxiIncomeReportError error) => new(error);
    private static TaxiIncomeReportResult Success(TaxiIncomeReportOrigin origin,
        TaxiIncomeProvider provider, DateOnly month, string version, TaxiIncomeReportAmounts amounts) =>
        new(TaxiIncomeReportError.None, new(origin, provider, month, version, amounts));
}
