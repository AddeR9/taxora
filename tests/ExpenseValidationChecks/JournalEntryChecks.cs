using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

internal static class JournalEntryChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    private static void Reject<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected rejection: " + name);
    }

    public static void Run()
    {
        var org = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var time = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var economicDate = new DateOnly(2026, 12, 2);
        var accountingDate = new DateOnly(2026, 12, 3);
        var ev = AccountingEvent.Restore(Guid.NewGuid(), org, Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Enum.GetValues<PaymentDirection>()[0], new SekAmount(1250m), economicDate, owner, time);
        PostingLine[] lines = [new("5611", PostingSide.Debit, new(1000m)),
            new("2641", PostingSide.Debit, new(250m)),
            new("1930", PostingSide.Credit, new(1250m))];
        var posting = new Posting(Guid.NewGuid(), ev, accountingDate, "journal-test-v1", lines);
        var confirmed = posting.Confirm(owner, time.AddMinutes(1));
        var year = new FiscalYear(Guid.NewGuid(), org, 2026);
        var period = year.OpenMonth(12, Guid.NewGuid());
        var id = Guid.NewGuid();
        JournalEntry Prepare(FiscalPeriod p, Guid revision, long number = 1,
            string description = "Synthetic fuel expense", Guid? by = null, DateTimeOffset? at = null) =>
            JournalEntry.PrepareRegistration(id, confirmed, p, revision, number,
                description, by ?? actor, at ?? time.AddMinutes(2));

        var entry = Prepare(period, period.Revision);
        Check(entry.Id == id && entry.OrganizationId == org && entry.FiscalYearId == year.Id &&
            entry.FiscalYear == 2026 && entry.Month == 12 && entry.PeriodRevision == period.Revision &&
            entry.RegistrationNumber == 1, "journal identity and period");
        Check(entry.PostingId == posting.Id && entry.EventId == ev.Id &&
            entry.DocumentId == ev.DocumentId && entry.DocumentRevision == ev.DocumentRevision &&
            entry.PaymentId == ev.PaymentId && entry.PaymentEvidenceId == ev.PaymentEvidenceId &&
            entry.AllocationId == ev.AllocationId,
            "exact source provenance");
        Check(entry.AccountingDate == accountingDate && entry.EconomicDate == economicDate &&
            entry.ConfirmedBy == owner && entry.ConfirmedAt == time.AddMinutes(1) &&
            entry.RegisteredBy == actor && entry.RegisteredAt == time.AddMinutes(2) &&
            entry.RuleVersion == posting.RuleVersion, "independent dates and audit");
        lines[0] = new("5010", PostingSide.Debit, new(1000m));
        Check(entry.Lines.Count == 3 && entry.Lines[0].Account == "5611" &&
            entry.TotalDebit == 1250m && entry.TotalCredit == 1250m, "immutable balanced lines");
        Reject<NotSupportedException>(() => ((IList<PostingLine>)entry.Lines)[0] = lines[0],
            "journal lines read only");

        Reject<ArgumentOutOfRangeException>(() => Prepare(period, period.Revision, 0), "positive number");
        Reject<ArgumentException>(() => Prepare(period, period.Revision, description: " "), "description");
        Reject<ArgumentException>(() => Prepare(period, period.Revision, by: Guid.Empty), "actor");
        Reject<ArgumentOutOfRangeException>(() => Prepare(period, period.Revision, at: time), "audit order");
        Reject<InvalidOperationException>(() => Prepare(period, Guid.NewGuid()), "stale period");
        var otherMonth = year.OpenMonth(11, Guid.NewGuid());
        Reject<InvalidOperationException>(() => Prepare(otherMonth, otherMonth.Revision), "wrong month");
        var foreign = new FiscalYear(Guid.NewGuid(), Guid.NewGuid(), 2026).OpenMonth(12, Guid.NewGuid());
        Reject<InvalidOperationException>(() => Prepare(foreign, foreign.Revision), "foreign tenant");
        var locked = period.Lock(period.Revision, Guid.NewGuid(), owner, time.AddMinutes(3));
        Reject<InvalidOperationException>(() => Prepare(locked, locked.Revision), "locked period");
        Check(entry.PeriodRevision == period.Revision, "historical entry unchanged by period lock");
        Console.WriteLine("Journal entry domain checks passed.");
    }
}
