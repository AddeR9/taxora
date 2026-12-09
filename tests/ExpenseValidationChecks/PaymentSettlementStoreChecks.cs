using Taxora.Domain.Accounting;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Domain.Payments;
using Taxora.Infrastructure.Persistence.Payments;

internal static class PaymentSettlementStoreChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    // Only the explicit CI fixture connection is accepted. No app configuration
    // or production fallback. The CI database is disposable.
    public static async Task RunAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(connection).Options;
        var org = Guid.NewGuid();
        var otherOrg = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var outsider = Guid.NewGuid();
        var viewer = Guid.NewGuid();
        var incoming = PaymentDirection.Incoming;
        var outgoing = PaymentDirection.Outgoing;
        Payment MakePayment(decimal amount, PaymentDirection direction = PaymentDirection.Outgoing) =>
            new(Guid.NewGuid(), org, Guid.NewGuid(), direction, new SekAmount(amount), new DateOnly(2026, 10, 3));
        SettlementDocument MakeDocument(decimal amount, PaymentDirection direction = PaymentDirection.Outgoing) =>
            new(Guid.NewGuid(), org, Guid.NewGuid(), direction, new SekAmount(amount));

        var p = MakePayment(100m);
        var p2 = MakePayment(100m);
        var d = MakeDocument(100m);
        var d2 = MakeDocument(100m);
        var d3 = MakeDocument(100m);
        var incomingPayment = MakePayment(100m, incoming);
        var incomingDocument = MakeDocument(100m, incoming);
        var p3 = MakePayment(100m);
        var p4 = MakePayment(100m);
        var d4 = MakeDocument(100m);
        var ambiguous = MakeDocument(100m);
        var ambiguous2 = new SettlementDocument(ambiguous.Id, org, Guid.NewGuid(), outgoing, new SekAmount(100m));

        await using (var seed = new TaxoraDb(options))
        {
            seed.Organizations.AddRange(new Organization { Id = org, DisplayName = "Payment CI" },
                new Organization { Id = otherOrg, DisplayName = "Other payment CI" });
            TaxoraUser User(Guid id) => new() { Id = id, Email = id + "@example.invalid",
                NormalizedEmail = (id + "@example.invalid").ToUpperInvariant() };
            seed.Users.AddRange(User(owner), User(outsider), User(viewer));
            seed.OrganizationMembers.AddRange(
                new OrganizationMember { OrganizationId = org, UserId = owner, Role = "owner" },
                new OrganizationMember { OrganizationId = otherOrg, UserId = outsider, Role = "owner" },
                new OrganizationMember { OrganizationId = org, UserId = viewer, Role = "viewer" });
            seed.Payments.AddRange(new[] { p, p2, p3, p4, incomingPayment }.Select(PaymentPersistenceMapper.ToRecord));
            seed.SettlementDocuments.AddRange(new[] { d, d2, d3, d4, incomingDocument, ambiguous, ambiguous2 }
                .Select(PaymentPersistenceMapper.ToRecord));
            await seed.SaveChangesAsync();
        }

        var store = new EfPaymentSettlementStore(options);
        var confirm = new ConfirmPaymentAllocation(store, TimeProvider.System);
        var release = new ReleasePaymentAllocation(store, TimeProvider.System);
        ConfirmSettlementRequest Request(Payment payment, SettlementDocument doc, decimal amount) =>
            new(org, owner, payment.Id, doc.Id, doc.Revision, Guid.NewGuid(), amount, true);
        Task<SettlementWriteResult> Confirm(ConfirmSettlementRequest request) =>
            confirm.ExecuteAsync(request, CancellationToken.None);
        Task<SettlementWriteResult> Release(Guid id, Guid? actor = null) =>
            release.ExecuteAsync(new(org, actor ?? owner, id, true), CancellationToken.None);

        var first = Request(p, d, 60m);
        Check((await Confirm(first with { Confirmed = false })).Error == SettlementWriteError.InvalidRequest,
            "explicit confirmation required");
        Check((await Confirm(first with { Amount = 0.001m })).Error == SettlementWriteError.InvalidRequest,
            "fractional ore rejected");
        Check((await Confirm(first with { ActorId = viewer })).Error == SettlementWriteError.NotAuthorized,
            "viewer cannot allocate");
        Check((await Confirm(first with { ActorId = outsider })).Error == SettlementWriteError.NotAuthorized,
            "other tenant owner cannot allocate");
        Check((await Confirm(first with { OrganizationId = otherOrg, ActorId = outsider })).Error ==
            SettlementWriteError.NotFound, "cross-tenant source lookup hides rows");
        Check((await Confirm(first with { DocumentRevision = Guid.NewGuid() })).Error ==
            SettlementWriteError.RevisionUnavailable, "wrong revision blocked");
        Check((await Confirm(Request(p, ambiguous, 1m))).Error == SettlementWriteError.RevisionUnavailable,
            "multiple stored revisions fail closed");
        Check((await Confirm(Request(p, incomingDocument, 1m))).DomainError == PaymentAllocationError.DirectionMismatch,
            "direction mismatch blocked by domain");
        Check((await Confirm(first)).Error == SettlementWriteError.None, "partial settlement saved");
        Check((await Confirm(first)).DomainError == PaymentAllocationError.DuplicateAllocation, "duplicate command rejected");
        Check((await Confirm(Request(p, d2, 41m))).DomainError == PaymentAllocationError.PaymentAmountExceeded,
            "payment aggregate limit");
        Check((await Confirm(Request(p2, d, 41m))).DomainError == PaymentAllocationError.DocumentAmountExceeded,
            "document aggregate limit");
        var split = Request(p, d2, 40m);
        Check((await Confirm(split)).Error == SettlementWriteError.None, "split payment");
        Check((await Release(first.AllocationId, viewer)).Error == SettlementWriteError.NotAuthorized,
            "viewer cannot release");
        Check((await Release(first.AllocationId)).Error == SettlementWriteError.None, "release saved");
        Check((await Release(first.AllocationId)).Error == SettlementWriteError.AlreadyReleased, "repeat release blocked");
        Check((await Confirm(Request(p, d3, 60m))).Error == SettlementWriteError.None, "released amount reusable");
        Check((await Confirm(Request(incomingPayment, incomingDocument, 100m))).Error == SettlementWriteError.None,
            "incoming settlement");
        var competing = await Task.WhenAll(Confirm(Request(p3, d4, 70m)), Confirm(Request(p4, d4, 70m)));
        Check(competing.Count(x => x.Error == SettlementWriteError.None) == 1 &&
            competing.All(x => x.Error == SettlementWriteError.None || x.Error == SettlementWriteError.Conflict ||
                x.DomainError == PaymentAllocationError.DocumentAmountExceeded),
            "competing confirmations cannot overallocate document");
        var cp = MakePayment(100m);
        var cd1 = MakeDocument(100m);
        var cd2 = MakeDocument(100m);
        await using (var seed = new TaxoraDb(options))
        {
            seed.Payments.Add(PaymentPersistenceMapper.ToRecord(cp));
            seed.SettlementDocuments.AddRange(PaymentPersistenceMapper.ToRecord(cd1), PaymentPersistenceMapper.ToRecord(cd2));
            await seed.SaveChangesAsync();
        }
        var samePayment = await Task.WhenAll(Confirm(Request(cp, cd1, 70m)), Confirm(Request(cp, cd2, 70m)));
        Check(samePayment.Count(x => x.Error == SettlementWriteError.None) == 1 &&
            samePayment.All(x => x.Error == SettlementWriteError.None || x.Error == SettlementWriteError.Conflict ||
                x.DomainError == PaymentAllocationError.PaymentAmountExceeded),
            "competing confirmations cannot overallocate payment");

        await using var read = new TaxoraDb(options);
        var history = await read.PaymentAllocations.AsNoTracking().Where(a => a.OrganizationId == org).ToListAsync();
        var released = history.Single(a => a.Id == first.AllocationId);
        Check(released.ReleasedAt != null && released.ReleasedBy == owner && released.ConfirmedBy == owner &&
            released.Amount == 60m && released.DocumentRevision == d.Revision, "confirmation audit retained on release");
        Check(history.Where(a => a.DocumentId == d4.Id && a.ReleasedAt == null).Sum(a => a.Amount) == 70m &&
            history.Where(a => a.PaymentId == cp.Id && a.ReleasedAt == null).Sum(a => a.Amount) == 70m,
            "persisted concurrent totals");
        Check(history.Count == 6, "only successful operations create records");
        Console.WriteLine("PostgreSQL settlement use case and concurrency checks passed.");

        var register = new RegisterSettlementEvent(new EfAccountingEventStore(options), TimeProvider.System);
        RegisterSettlementEventRequest EventRequest(ConfirmSettlementRequest source) =>
            new(org, owner, source.AllocationId, source.DocumentRevision, Guid.NewGuid(), true);
        Task<AccountingEventRegistrationResult> Register(RegisterSettlementEventRequest request) =>
            register.ExecuteAsync(request, CancellationToken.None);
        var eventRequest = EventRequest(split);
        Check((await Register(eventRequest with { Confirmed = false })).Error == AccountingEventRegistrationError.InvalidRequest,
            "explicit event confirmation required");
        Check((await Register(eventRequest with { ActorId = viewer })).Error == AccountingEventRegistrationError.NotAuthorized,
            "viewer cannot register event");
        Check((await Register(eventRequest with { OrganizationId = otherOrg, ActorId = outsider })).Error ==
            AccountingEventRegistrationError.NotFound, "event source tenant isolation");
        Check((await Register(eventRequest with { DocumentRevision = Guid.NewGuid() })).Error ==
            AccountingEventRegistrationError.RevisionUnavailable, "event revision checked");
        Check((await Register(EventRequest(first))).Error == AccountingEventRegistrationError.ReleasedAllocation,
            "released source cannot create event");
        var registered = await Register(eventRequest);
        Check(registered.Error == AccountingEventRegistrationError.None &&
            registered.Event is { } e && e.Id == eventRequest.EventId && e.Amount.Value == 40m &&
            e.OccurredOn == p.PaymentDate && e.PaymentEvidenceId == p.EvidenceId,
            "register event from allocated amount and payment date");
        Check((await Register(eventRequest with { EventId = Guid.NewGuid() })).Error ==
            AccountingEventRegistrationError.AlreadyRegistered, "same allocation cannot create a second event");
        Check((await Release(split.AllocationId)).Error == SettlementWriteError.EventRegistered,
            "registered event protects settlement history");
        // Use the already-persisted winner of the same-payment concurrency scenario.
        var winner = history.Single(a => a.PaymentId == cp.Id && a.ReleasedAt == null);
        var raceRequest = new RegisterSettlementEventRequest(org, owner, winner.Id,
            winner.DocumentRevision, Guid.NewGuid(), true);
        var registrationTask = Register(raceRequest);
        var releaseTask = Release(winner.Id);
        await Task.WhenAll(registrationTask, releaseTask);
        var raceEvent = await registrationTask;
        var raceRelease = await releaseTask;
        Check((raceEvent.Error == AccountingEventRegistrationError.None) !=
            (raceRelease.Error == SettlementWriteError.None), "registration and release cannot both succeed");
        var eventRows = await read.AccountingEvents.AsNoTracking().Where(x => x.OrganizationId == org).ToListAsync();
        var restored = AccountingEventPersistenceMapper.ToDomain(eventRows.Single(x => x.AllocationId == split.AllocationId));
        Check(restored.Id == registered.Event!.Id && restored.DocumentRevision == split.DocumentRevision &&
            restored.EvidenceConfirmedAt == registered.Event.EvidenceConfirmedAt && restored.Amount.Value == 40m,
            "event snapshot round trip");
        var raceRow = await read.PaymentAllocations.AsNoTracking().SingleAsync(a => a.Id == winner.Id);
        Check(!eventRows.Any(x => x.AllocationId == winner.Id) || raceRow.ReleasedAt == null,
            "no persisted event with released source");
        Console.WriteLine("PostgreSQL accounting event registration checks passed.");
        await AccountingWorkspaceChecks.RunAsync(options, org, owner, viewer, outsider, registered.Event!);
    }
}
