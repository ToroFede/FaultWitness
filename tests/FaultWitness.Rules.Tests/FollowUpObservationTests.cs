using FaultWitness.Core;
using FaultWitness.Platform;

namespace FaultWitness.Rules.Tests;

public sealed class FollowUpObservationTests
{
    private sealed class Clock : TimeProvider
    {
        private readonly DateTimeOffset initial = new(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
        public TimeSpan Elapsed { get; set; }
        public override DateTimeOffset GetUtcNow() => initial + Elapsed;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private sealed class Progress : IProgress<ObservationStage>
    {
        public List<ObservationStage> Stages { get; } = [];
        public void Report(ObservationStage value) => Stages.Add(value);
    }

    private sealed class Candidate(DateTimeOffset start, int? code) : SelectedAppObserver.IObservedProcess
    {
        public DateTimeOffset StartedUtc => start;
        public bool Disposed { get; private set; }
        public string Version => "1.2.3.4";
        public bool HasExited => true;
        public int? ExitCode => code;
        public DateTimeOffset? ExitUtc => start.AddSeconds(1);
        public void Dispose() => Disposed = true;
    }

    [Theory]
    [InlineData(0, TrialObservation.RegularExit)]
    [InlineData(5, TrialObservation.NonzeroExit)]
    [InlineData(null, TrialObservation.Incomplete)]
    public async Task OnlyAnObservedZeroExitIsRegular(int? exitCode, TrialObservation expected)
    {
        var clock = new Clock();
        var since = clock.GetUtcNow();
        using var old = new Candidate(since.AddMinutes(-4), 0);
        using var selected = new Candidate(since.AddSeconds(1), exitCode);
        var progress = new Progress();
        SelectedAppObserver.IObservedProcess[] Snapshot()
        {
            clock.Elapsed = TimeSpan.FromSeconds(2);
            return [old, selected];
        }
        var result = await SelectedAppObserver.ObserveCoreAsync(TrialScenario.Workload, TimeSpan.FromSeconds(10), progress,
            clock, Snapshot, TimeSpan.Zero, CancellationToken.None);
        Assert.Equal(expected, result.Observation);
        Assert.Equal(since.AddSeconds(1), result.StartUtc);
        Assert.Equal(since.AddSeconds(2), result.EndUtc);
        Assert.Equal("1.2.3.4", result.AppVersion);
        Assert.Equal(TrialDeclaration.Unknown, result.Declaration);
        Assert.Equal([ObservationStage.Waiting, ObservationStage.Running], progress.Stages);
        Assert.True(old.Disposed && selected.Disposed);
    }

    [Fact]
    public async Task NeverLaunchedOrAmbiguousProcessesLeaveIncompleteEvidence()
    {
        var clock = new Clock();
        var since = clock.GetUtcNow();
        var iterations = 0;
        var waiting = await SelectedAppObserver.ObserveCoreAsync(TrialScenario.Usual, TimeSpan.FromMinutes(30), null, clock,
            () => { iterations++; clock.Elapsed += TimeSpan.FromSeconds(2); return []; }, TimeSpan.Zero, CancellationToken.None);
        Assert.Equal(900, iterations);
        Assert.Equal(TrialObservation.Incomplete, waiting.Observation);
        clock.Elapsed = TimeSpan.Zero;
        using var first = new Candidate(since.AddSeconds(1), 0);
        using var second = new Candidate(since.AddSeconds(1), 0);
        var ambiguous = await SelectedAppObserver.ObserveCoreAsync(TrialScenario.Usual, TimeSpan.FromSeconds(10), null, clock,
            () => { clock.Elapsed += TimeSpan.FromSeconds(2); return [first, second]; }, TimeSpan.Zero, CancellationToken.None);
        Assert.True(first.Disposed && second.Disposed);
        Assert.Equal(TrialObservation.Incomplete, ambiguous.Observation);
    }

    [Fact]
    public async Task StopInterruptsWaitingBeforeAnotherPoll()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var run = SelectedAppObserver.ObserveCoreAsync(TrialScenario.Usual, TimeSpan.FromMinutes(30), null, TimeProvider.System,
            () => { calls++; return []; }, TimeSpan.FromMinutes(10), cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task UnsafeNameAndOverlongDurationRejectedBeforeProcessDiscovery()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => SelectedAppObserver.ObserveAsync("../Other.exe", TrialScenario.Usual,
            TimeSpan.FromMinutes(10), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => SelectedAppObserver.ObserveAsync("Example.exe", TrialScenario.Usual,
            TimeSpan.FromHours(2), CancellationToken.None));
    }
}
