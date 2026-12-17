using FaultWitness.Core;
using FaultWitness.Storage;

namespace FaultWitness.App;

/// <summary>One opt-in case. Queue profile operations in request order, including retention changes.</summary>
public sealed class FollowUpWorkflow
{
    private readonly string? profile;
    private readonly TimeProvider clock;
    private Task pending = Task.CompletedTask;
    private int requestedRetention;
    private int retention;
    private bool transient;
    public FollowUpCase? Current { get; private set; }
    public bool Error { get; private set; }
    public bool Persistent => profile is not null && retention > 0 && !transient;
    public Task Ready => pending;
    public event Action? Changed;

    public FollowUpWorkflow(string? profile, int retention, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.profile = profile;
        this.retention = requestedRetention = retention;
        if (profile is not null && Directory.Exists(profile))
            pending = LoadAsync(Task.CompletedTask, retention);
    }

    private FollowUpStore Store => new(profile!, clock);

    public Task RetainAsync(int days)
    {
        if (days == requestedRetention && !Error) return pending;
        requestedRetention = days;
        return pending = LoadAsync(pending, days);
    }

    private async Task LoadAsync(Task previous, int days)
    {
        await previous.ConfigureAwait(true);
        retention = days;
        if (days == 0 && Current is not null) transient = true;
        if (profile is null) return;
        try
        {
            var saved = await Task.Run(() => Store.LoadAsync(days, CancellationToken.None)).ConfigureAwait(true);
            if (days == 0) transient = Current is not null;
            else if (!transient) Current = saved;
            Error = false;
        }
        catch (Exception ex) when (StorageFailure(ex)) { Error = true; }
        Changed?.Invoke();
    }

    public Task BeginAsync(Incident incident, bool imported, ScanResult result)
    {
        if (imported || result.Coverage.Any(c => c.SourceType == SourceType.Imported) ||
            !result.Incidents.Any(i => ReferenceEquals(i, incident))) return Task.CompletedTask;
        return pending = ApplyAsync(pending, current => current ?? FollowUpCase.Start(incident, false, clock.GetUtcNow()));
    }

    public Task NoteAsync(TrialDeclaration declaration) =>
        pending = ApplyAsync(pending, current => current is null ? null : current with { Declaration = declaration });

    public Task MarkAsync(TrialChangeKind kind, bool multiple) =>
        pending = ApplyAsync(pending, current => current?.AddChange(clock.GetUtcNow(), multiple, kind));

    public Task RecordAsync(TrialSession trial) =>
        pending = ApplyAsync(pending, current => current?.AddSession(trial));

    public Task ReassessAsync(ScanResult result, bool imported)
    {
        if (imported || Current is null && pending.IsCompleted) return pending;
        return pending = ApplyAsync(pending, current => current?.Reassess(result));
    }

    public Task RemoveAsync() => pending = ApplyAsync(pending, _ => null, true);

    private async Task ApplyAsync(Task previous, Func<FollowUpCase?, FollowUpCase?> update, bool remove = false)
    {
        await previous.ConfigureAwait(true);
        try
        {
            if (remove)
            {
                if (profile is not null) await Store.DeleteAsync(CancellationToken.None).ConfigureAwait(true);
                Current = null;
                transient = false;
            }
            else
            {
                var old = Current;
                var next = await Task.Run(() => update(old)).ConfigureAwait(true);
                if (next is null || ReferenceEquals(old, next)) return;
                if (old is null) transient = profile is null || retention == 0;
                if (Persistent)
                {
                    var days = retention;
                    var store = Store;
                    await Task.Run(() => store.SaveAsync(next, days, CancellationToken.None)).ConfigureAwait(true);
                    Current = await store.LoadAsync(days, CancellationToken.None).ConfigureAwait(true);
                }
                else Current = next;
            }
            Error = false;
        }
        catch (Exception ex) when (StorageFailure(ex)) { Error = true; }
        Changed?.Invoke();
    }

    private static bool StorageFailure(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or NotSupportedException or System.Security.SecurityException;
}
