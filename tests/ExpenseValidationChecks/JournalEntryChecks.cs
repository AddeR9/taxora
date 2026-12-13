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
        // Reversal uses a new registration number and exact opposite lines,
        // never a fabricated payment or a mutation of the original journal.
        var reversalId = Guid.NewGuid();
        var reversalDate = new DateOnly(2026, 12, 12);
        var reversalTime = time.AddMinutes(5);
        JournalReversal Reverse(FiscalPeriod p, Guid revision, long number = 2,
            string reason = "Wrong amount", Guid? by = null, DateTimeOffset? at = null,
            DateOnly? date = null, Guid? newId = null) =>
            JournalReversal.PrepareRegistration(newId ?? reversalId, entry, p, revision,
                number, date ?? reversalDate, reason, by ?? actor, at ?? reversalTime);

        var reversal = Reverse(period, period.Revision);
        Check(reversal.Id == reversalId && reversal.OriginalEntryId == entry.Id &&
            reversal.OriginalFiscalYearId == entry.FiscalYearId &&
            reversal.OriginalRegistrationNumber == entry.RegistrationNumber &&
            reversal.OrganizationId == org && reversal.RegistrationNumber == 2 &&
            reversal.FiscalYearId == year.Id && reversal.FiscalYear == 2026 &&
            reversal.Month == 12 && reversal.PeriodRevision == period.Revision,
            "reversal retains original identity and independent registration");
        Check(reversal.AccountingDate == reversalDate && reversal.Reason == "Wrong amount" &&
            reversal.RegisteredBy == actor && reversal.RegisteredAt == reversalTime,
            "reversal explicit date, reason and audit");
        Check(reversal.Lines.Count == entry.Lines.Count &&
            reversal.Lines.Zip(entry.Lines).All(pair => pair.First.Account == pair.Second.Account &&
                pair.First.Debit == pair.Second.Credit && pair.First.Credit == pair.Second.Debit),
            "reversal exactly mirrors every original line");
        Check(reversal.TotalDebit == entry.TotalCredit && reversal.TotalCredit == entry.TotalDebit &&
            entry.Lines.Concat(reversal.Lines).GroupBy(l => l.Account)
                .All(g => g.Sum(l => l.Debit - l.Credit) == 0m), "original plus reversal nets to zero per account");
        Check(entry.RegistrationNumber == 1 && entry.Lines[0].Side == PostingSide.Debit,
            "original entry unchanged");
        Reject<NotSupportedException>(() => ((IList<PostingLine>)reversal.Lines)[0] = lines[0],
            "reversal lines read only");
        Reject<ArgumentException>(() => Reverse(period, period.Revision, newId: entry.Id), "distinct identity");
        Reject<ArgumentException>(() => Reverse(period, period.Revision, by: Guid.Empty), "reversal actor");
        Reject<ArgumentException>(() => Reverse(period, period.Revision, reason: " "), "reversal reason");
        Reject<ArgumentException>(() => Reverse(period, period.Revision, reason: new string('x', 501)), "reason limit");
        Reject<ArgumentOutOfRangeException>(() => Reverse(period, period.Revision, number: 1), "number after original");
        Reject<ArgumentOutOfRangeException>(() => Reverse(period, period.Revision, at: time), "audit chronology");
        Reject<InvalidOperationException>(() => Reverse(period, Guid.NewGuid()), "stale correction period");
        Reject<InvalidOperationException>(() => Reverse(locked, locked.Revision), "locked correction period");
        Reject<InvalidOperationException>(() => Reverse(foreign, foreign.Revision), "foreign correction tenant");
        Reject<InvalidOperationException>(() => Reverse(otherMonth, otherMonth.Revision), "wrong correction period");
        Reject<InvalidOperationException>(() => Reverse(period, period.Revision, date: accountingDate.AddDays(-1)),
            "correction cannot predate original");
        var nextYear = new FiscalYear(Guid.NewGuid(), org, 2027).OpenMonth(1, Guid.NewGuid());
        Reject<InvalidOperationException>(() => Reverse(nextYear, nextYear.Revision, date: new DateOnly(2027, 1, 1)),
            "cross-year corrections deferred");

        // A later open month of the same year is valid even when the original
        // month is closed; the original snapshot is never reopened or changed.
        var earlierPeriod = year.OpenMonth(11, Guid.NewGuid());
        var earlierPosting = new Posting(Guid.NewGuid(), ev, new DateOnly(2026, 11, 30),
            "journal-test-v1", posting.Lines);
        var earlier = JournalEntry.PrepareRegistration(Guid.NewGuid(), earlierPosting.Confirm(owner, time.AddMinutes(1)),
            earlierPeriod, earlierPeriod.Revision, 1, "Earlier entry", actor, time.AddMinutes(2));
        var earlierLocked = earlierPeriod.Lock(earlierPeriod.Revision, Guid.NewGuid(), owner, time.AddMinutes(3));
        var laterCorrection = JournalReversal.PrepareRegistration(Guid.NewGuid(), earlier, period,
            period.Revision, 3, reversalDate, "Correction in open month", actor, reversalTime);
        Check(earlierLocked.IsLocked && laterCorrection.Month == 12 &&
            earlier.Month == 11 && laterCorrection.OriginalEntryId == earlier.Id,
            "later open correction month does not reopen original");
        var cashPosting = new Posting(Guid.NewGuid(), ev, accountingDate, CashRecognitionPolicy.RuleVersion,
            [new("5611",PostingSide.Debit,new(1000m)),new("2641",PostingSide.Debit,new(250m)),
                new("1930",PostingSide.Credit,new(1250m))]);
        var cashOriginal = JournalEntry.PrepareRegistration(Guid.NewGuid(), cashPosting.Confirm(owner,time.AddMinutes(1)),
            period,period.Revision,1,"Cash expense",actor,time.AddMinutes(2));
        var replacementLines = JournalReplacement.BuildLines(cashOriginal,"5613");
        Check(replacementLines.Count==3 && replacementLines[0].Account=="5613" &&
            replacementLines[0].Debit==1000m && replacementLines[1].Account=="2641" &&
            replacementLines[1].Debit==250m && replacementLines[2].Account=="1930" &&
            replacementLines[2].Credit==1250m && cashOriginal.Lines[0].Account=="5611",
            "replacement changes only expense account");
        Reject<InvalidOperationException>(()=>JournalReplacement.BuildLines(cashOriginal,"5611"),"same account");
        Reject<InvalidOperationException>(()=>JournalReplacement.BuildLines(cashOriginal,"2641"),"unsupported account");
        Reject<InvalidOperationException>(()=>JournalReplacement.BuildLines(entry,"5613"),"unsupported original rule");
        Console.WriteLine("Journal entry domain checks passed.");
    }
}
