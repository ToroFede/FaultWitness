using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Persistence")]
public sealed class FollowUpStorageTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static FollowUpCase Create(DateTimeOffset now)
    {
        var seed = SyntheticResults.Incident(0, now);
        var anchor = seed.AnchorEvent with { Process = @"C:\Users\synthetic-private\Trial.exe", Module = "PrivateModule.dll" };
        var incident = seed with { Category = IncidentCategory.ApplicationCrash, Signature = "synthetic-private signature", AnchorEvent = anchor };
        return FollowUpCase.Start(incident, false, now)!.AddChange(now, false, TrialChangeKind.Settings)
            .AddSession(TrialSession.Guided(now.AddHours(1), now.AddHours(2), TrialScenario.Usual, TrialDeclaration.Completed));
    }

    [Fact]
    public async Task ReopenKeepsStructuredFieldsInTheChosenProfileAndNoRawEvidence()
    {
        var root = Directory.CreateTempSubdirectory("FaultWitness-trials-");
        try
        {
            var profile = Path.Combine(root.FullName, "one");
            var other = Path.Combine(root.FullName, "two");
            var now = new DateTimeOffset(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
            var clock = new Clock(now);
            var token = TestContext.Current.CancellationToken;
            var state = Create(now) with { Declaration = TrialDeclaration.Hung };
            var key = TrialSignal.Key("synthetic-private sensor");
            state = state with { Sessions = [state.Sessions[0] with { Signals = [new(TrialSignalKind.Module, key, TrialSignalSource.SessionInventory, true)] }] };
            var store = new FollowUpStore(profile, clock);
            Assert.Null(await store.LoadAsync(7, token));
            Assert.False(Directory.Exists(profile));
            await store.SaveAsync(state, 7, token);
            var reopened = await new FollowUpStore(profile, clock).LoadAsync(7, token);
            Assert.NotNull(reopened);
            Assert.Equal(TrialDeclaration.Hung, reopened.Declaration);
            Assert.Equal(TrialChangeKind.Settings, Assert.Single(reopened.Changes).Kind);
            Assert.Equal(TrialDeclaration.Completed, Assert.Single(reopened.Sessions).Declaration);
            Assert.Null(await new FollowUpStore(other, clock).LoadAsync(7, token));
            var json = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(profile)), token);
            Assert.Contains("\"Version\":2", json, StringComparison.Ordinal);
            Assert.DoesNotContain("synthetic-private", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PrivateModule", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Users", json, StringComparison.OrdinalIgnoreCase);
            var report = ReportExporter.ToJson(SyntheticResults.Create(1), new ExportPrivacyOptions());
            Assert.DoesNotContain(key, report, StringComparison.Ordinal);
            Assert.DoesNotContain("TrialDeclaration", report, StringComparison.Ordinal);

            await store.DeleteAsync(token);
            Assert.Empty(Directory.GetFiles(profile));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task DisabledAndExpiredCasesLeaveNoTrialFile()
    {
        var root = Directory.CreateTempSubdirectory("FaultWitness-trials-");
        try
        {
            var profile = Path.Combine(root.FullName, "profile");
            var now = new DateTimeOffset(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
            var clock = new Clock(now);
            var token = TestContext.Current.CancellationToken;
            var state = Create(now);
            var store = new FollowUpStore(profile, clock);
            await store.SaveAsync(state, 0, token);
            Assert.False(Directory.Exists(profile));
            await store.SaveAsync(state, 7, token);
            Assert.Null(await store.LoadAsync(0, token));
            Assert.Empty(Directory.GetFiles(profile));
            await store.SaveAsync(state, 7, token);
            clock.Now = now.AddDays(8);
            Assert.Null(await store.LoadAsync(7, token));
            Assert.Empty(Directory.GetFiles(profile));
            await store.SaveAsync(state, 7, token);
            Assert.Empty(Directory.GetFiles(profile));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task CorruptOrUnboundedSessionFieldsCannotReachObserver()
    {
        var root = Directory.CreateTempSubdirectory("FaultWitness-trials-");
        try
        {
            var now = new DateTimeOffset(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
            var token = TestContext.Current.CancellationToken;
            var store = new FollowUpStore(root.FullName, new Clock(now));
            var state = Create(now);
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(state with { AppName = "../elsewhere" }, 7, token));
            Assert.Empty(root.GetFiles());
            await store.SaveAsync(state, 7, token);
            var file = Assert.Single(root.GetFiles()).FullName;
            await File.WriteAllTextAsync(file, """{"Version":1,"Case":null}""", token);
            Assert.Null(await store.LoadAsync(7, token));
            await File.WriteAllTextAsync(file, "bad", token);
            Assert.Null(await store.LoadAsync(7, token));
            await store.DeleteAsync(token);
            Assert.Empty(root.GetFiles());
        }
        finally { root.Delete(true); }
    }
}
