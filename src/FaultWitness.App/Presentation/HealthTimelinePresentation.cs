using System.Globalization;
using FaultWitness.Core;

namespace FaultWitness.App.Presentation;

/// <summary>A single UTC scale shared by recurrence markers, incident buckets and source coverage.</summary>
public sealed record HealthTimelineWindow(
    DateTimeOffset? AnalysisStartUtc,
    DateTimeOffset? AnalysisEndUtc,
    DateTimeOffset? DisplayStartUtc,
    DateTimeOffset? DisplayEndUtc,
    bool HasKnownAnalysisInterval,
    bool IncludesIncidentsOutsideAnalysisInterval,
    int OutsideIncidentCount)
{
    public bool HasDisplayInterval => DisplayStartUtc is not null && DisplayEndUtc is not null;
    public bool IsPointInterval => HasDisplayInterval && DisplayStartUtc == DisplayEndUtc;
    public long SpanTicks => HasDisplayInterval ? DisplayEndUtc!.Value.UtcTicks - DisplayStartUtc!.Value.UtcTicks : 0;

    public double Position(DateTimeOffset timestampUtc)
    {
        if (!HasDisplayInterval || SpanTicks <= 0) return 0.5;
        return Math.Clamp((timestampUtc.ToUniversalTime().UtcTicks - DisplayStartUtc!.Value.UtcTicks) / (double)SpanTicks, 0, 1);
    }

    public int BucketIndex(DateTimeOffset timestampUtc, int bucketCount)
    {
        if (bucketCount <= 1 || SpanTicks <= 0) return 0;
        var elapsed = timestampUtc.ToUniversalTime().UtcTicks - DisplayStartUtc!.Value.UtcTicks;
        if (elapsed <= 0) return 0;
        if (elapsed >= SpanTicks) return bucketCount - 1;
        return Math.Clamp((int)((Int128)elapsed * bucketCount / SpanTicks), 0, bucketCount - 1);
    }

    public DateTimeOffset Boundary(int index, int bucketCount)
    {
        if (!HasDisplayInterval) return DateTimeOffset.MinValue;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucketCount);
        if (index <= 0) return DisplayStartUtc!.Value;
        if (index >= bucketCount) return DisplayEndUtc!.Value;
        var elapsed = (long)((Int128)SpanTicks * index / bucketCount);
        return new DateTimeOffset(DisplayStartUtc!.Value.UtcTicks + elapsed, TimeSpan.Zero);
    }
}

public sealed record HealthTimelineMarkerPresentation(IncidentRow Occurrence, double Position, string Label)
{
    public string AccessibleName => Occurrence.HealthAccessibleName;
    public Guid IncidentId => Occurrence.Incident.Id;
    public DateTimeOffset TimestampUtc => Occurrence.Incident.StartTimeUtc.ToUniversalTime();
}

public sealed record HealthTimelineMarkerClusterPresentation(double Position, int Count, IReadOnlyList<Guid> IncidentIds);

public sealed record HealthTrendBucketPresentation(
    int Index,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    IReadOnlyList<Guid> IncidentIds,
    int Count,
    IReadOnlyList<HealthSeverityCountPresentation> SeverityCounts,
    IncidentSeverity? MaximumSeverity,
    string MaximumSeverityLabel,
    string SeveritySummary,
    string Interval,
    string AxisLabel,
    string AccessibleName,
    bool IsSelected)
{
    public string SelectedAccessibleName => IsSelected ? AccessibleName + " · " + SelectedLabel : AccessibleName;
    public string SeverityAndMaximumDisplay => MaximumSeverityDisplay.Length > 0
        ? SeveritySummary + " · " + MaximumSeverityDisplay : SeveritySummary;
    public string? RangeAxisLabel { get; init; }
    public string SelectedLabel { get; init; } = string.Empty;
    public string CountText { get; init; } = string.Empty;
    public string IncidentUnit { get; init; } = string.Empty;
    public string MaximumSeverityDisplay { get; init; } = string.Empty;
    public AttentionLevel? AxisPriority { get; init; }
    public TrendBucketPresentation PlotBucket => new(Index, StartUtc, EndUtc, IncidentIds,
        Count, "Unknown", string.Empty, Interval, AxisLabel,
        Count == 0 ? 4 : 14, IsSelected, AccessibleName, null, SelectedLabel) { AxisPriority = AxisPriority, RangeAxisLabel = RangeAxisLabel };
}

public sealed record HealthSeverityCountPresentation(IncidentSeverity Severity, string Label, int Count);

public sealed record HealthCoverageLanePresentation(
    CoverageDetailPresentation Detail,
    string Name,
    string StateLabel,
    string SourceIntervalLabel,
    string AccessibleName,
    double? StartPosition,
    double? EndPosition,
    bool HasValidInterval,
    bool IsComplete,
    bool IsPartial,
    bool IsUnavailable,
    bool IsAccessDenied,
    bool IsNotSupported,
    bool IsUnknownInterval,
    bool IsOutsideDisplayWindow);

/// <summary>Time arithmetic and bucket rules kept independent from the view so exact boundaries can be verified.</summary>
public static class HealthTimelinePresentation
{
    public static HealthTimelineWindow ResolveWindow(
        DateTimeOffset? requestedStartUtc,
        DateTimeOffset? requestedEndUtc,
        bool imported,
        IReadOnlyList<SourceCoverage> coverage,
        IReadOnlyList<IncidentRow> occurrences)
    {
        DateTimeOffset? analysisStart = null;
        DateTimeOffset? analysisEnd = null;

        if (imported)
        {
            // Imported data has a dated sample interval only when at least one source supplies both ordered ends.
            var bounded = coverage.Where(IsOrderedInterval).ToArray();
            if (bounded.Length > 0)
            {
                analysisStart = bounded.Min(source => source.ExaminedFromUtc!.Value).ToUniversalTime();
                analysisEnd = bounded.Max(source => source.ExaminedToUtc!.Value).ToUniversalTime();
            }
        }
        else if (requestedStartUtc is { } from && requestedEndUtc is { } to && from.ToUniversalTime() <= to.ToUniversalTime())
        {
            analysisStart = from.ToUniversalTime();
            analysisEnd = to.ToUniversalTime();
        }

        var hasKnownInterval = analysisStart is not null && analysisEnd is not null;
        var displayStart = analysisStart;
        var displayEnd = analysisEnd;
        var outsideCount = 0;
        if (hasKnownInterval)
        {
            DateTimeOffset? earliestOutside = null;
            DateTimeOffset? latestOutside = null;
            foreach (var row in occurrences)
            {
                var timestamp = row.Incident.StartTimeUtc.ToUniversalTime();
                if (timestamp < analysisStart!.Value)
                {
                    earliestOutside = earliestOutside is null || timestamp < earliestOutside ? timestamp : earliestOutside;
                    outsideCount++;
                }
                else if (timestamp > analysisEnd!.Value)
                {
                    latestOutside = latestOutside is null || timestamp > latestOutside ? timestamp : latestOutside;
                    outsideCount++;
                }
            }
            if (earliestOutside is { } earlier) displayStart = earlier;
            if (latestOutside is { } later) displayEnd = later;
        }
        else if (occurrences.Count > 0)
        {
            displayStart = occurrences.Min(row => row.Incident.StartTimeUtc).ToUniversalTime();
            displayEnd = occurrences.Max(row => row.Incident.StartTimeUtc).ToUniversalTime();
        }

        return new HealthTimelineWindow(analysisStart, analysisEnd, displayStart, displayEnd,
            hasKnownInterval, outsideCount > 0, outsideCount);
    }

    public static HealthTimelineMarkerPresentation[] BuildMarkers(
        IReadOnlyList<IncidentRow> occurrences,
        HealthTimelineWindow window,
        CultureInfo culture)
    {
        if (!window.HasDisplayInterval) return [];
        return occurrences.DistinctBy(row => row.Incident.Id)
            .OrderBy(row => row.Incident.StartTimeUtc)
            .Select(row => new HealthTimelineMarkerPresentation(row,
                window.Position(row.Incident.StartTimeUtc),
                row.Incident.StartTimeUtc.ToLocalTime().ToString("t", culture)))
            .ToArray();
    }

    public static HealthTimelineMarkerClusterPresentation[] ClusterMarkers(
        IReadOnlyList<HealthTimelineMarkerPresentation> markers,
        double width,
        double minimumSeparation = 10)
    {
        if (markers.Count == 0) return [];
        var ordered = markers.OrderBy(marker => marker.Position).ToArray();
        var result = new List<HealthTimelineMarkerClusterPresentation>();
        var cluster = new List<HealthTimelineMarkerPresentation> { ordered[0] };
        var firstX = ordered[0].Position * Math.Max(0, width);
        foreach (var marker in ordered.Skip(1))
        {
            var x = marker.Position * Math.Max(0, width);
            if (x - firstX < minimumSeparation)
            {
                cluster.Add(marker);
                continue;
            }
            result.Add(CreateCluster(cluster));
            cluster = [marker];
            firstX = x;
        }
        result.Add(CreateCluster(cluster));
        return result.ToArray();
    }

    public static HealthTrendBucketPresentation[] BuildTrendBuckets(
        IReadOnlyList<IncidentRow> incidents,
        HealthTimelineWindow window,
        IReadOnlyList<SourceCoverage> coverage,
        FaultWitness.Localization.LocalizationService text,
        int? selectedIndex)
    {
        if (!window.HasDisplayInterval) return [];
        var distinct = incidents.DistinctBy(row => row.Incident.Id).ToArray();
        var bucketCount = window.IsPointInterval ? 1 : 8;
        var rows = Enumerable.Range(0, bucketCount).Select(_ => new List<IncidentRow>()).ToArray();
        foreach (var row in distinct) rows[window.BucketIndex(row.Incident.StartTimeUtc, bucketCount)].Add(row);

        return Enumerable.Range(0, bucketCount).Select(index =>
        {
            var start = window.Boundary(index, bucketCount);
            var end = window.Boundary(index + 1, bucketCount);
            var members = rows[index].OrderByDescending(row => row.Incident.StartTimeUtc).ToArray();
            var severityCounts = Enum.GetValues<IncidentSeverity>()
                .Select(severity => new HealthSeverityCountPresentation(severity, text.Get("Severity" + severity),
                    members.Count(row => row.Incident.Severity == severity)))
                .Where(item => item.Count > 0).ToArray();
            IncidentSeverity? maximum = members.Length == 0 ? null : members.Max(row => row.Incident.Severity);
            var maximumLabel = maximum is { } severity ? text.Get("Severity" + severity) : text.Get("NotAvailable");
            var severitySummary = severityCounts.Length == 0 ? text.Get("NotAvailable") : string.Join(" · ",
                severityCounts.Select(item => item.Label + ": " + item.Count.ToString(text.Culture)));
            var localStart = start.ToLocalTime();
            var localEnd = end.ToLocalTime();
            var interval = FormatLocalInterval(localStart, localEnd, text.Culture);
            var exactInterval = FormatExactInterval(start, end, text.Culture);
            var laneHint = coverage.Count == 0 ? text.Get("CoverageNotChecked") : text.Get("DashboardCoverageLanes");
            var accessible = text.Format("DashboardBucketAccessible", exactInterval,
                members.Length.ToString(text.Culture), laneHint) + " · " + severitySummary +
                (maximum is null ? string.Empty : " · " + text.Format("HealthMaximumSeverity", maximumLabel));
            var representative = members.MinBy(row => row.Priority);
            var tick = (representative?.Incident.StartTimeUtc ?? start).ToLocalTime();
            if (representative is not null)
                accessible += " · " + text.Format("PolishUiBarIncident", tick.ToString("g", text.Culture) +
                    " UTC" + tick.ToString("zzz", CultureInfo.InvariantCulture));
            return new HealthTrendBucketPresentation(index, start, end,
                members.Select(row => row.Incident.Id).ToArray(), members.Length, severityCounts,
                maximum, maximumLabel, severitySummary, interval,
                tick.ToString(window.SpanTicks <= TimeSpan.TicksPerDay ? "t" : "d MMM", text.Culture),
                accessible, selectedIndex == index)
            {
                RangeAxisLabel = index == bucketCount - 1 && window.SpanTicks > TimeSpan.TicksPerDay
                    ? TrendBucketPresentation.TwoDayLabel(localStart, localEnd, text.Culture) : null,
                AxisPriority = representative?.Priority,
                SelectedLabel = text.Get("DashboardSelectionCurrent"),
                CountText = members.Length.ToString(text.Culture),
                IncidentUnit = text.Get("DashboardIncidentUnit"),
                MaximumSeverityDisplay = text.Format("HealthMaximumSeverity", maximumLabel)
            };
        }).ToArray();
    }

    public static HealthCoverageLanePresentation[] BuildCoverageLanes(
        IReadOnlyList<CoverageDetailPresentation> details,
        HealthTimelineWindow window,
        FaultWitness.Localization.LocalizationService text)
    {
        var duplicateNames = details.GroupBy(detail => detail.Name, StringComparer.CurrentCulture)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.CurrentCulture);
        var ordinals = new Dictionary<string, int>(StringComparer.CurrentCulture);
        var names = details.Select(detail =>
        {
            if (!duplicateNames.Contains(detail.Name)) return detail.Name;
            var ordinal = ordinals.GetValueOrDefault(detail.Name) + 1;
            ordinals[detail.Name] = ordinal;
            return detail.Name + " (" + ordinal.ToString(text.Culture) + ")";
        }).ToArray();
        if (!window.HasDisplayInterval) return details.Select((detail, index) => CreateLane(detail, names[index], null, null, false, false, text)).ToArray();
        return details.Select((detail, index) =>
        {
            var source = detail.Source;
            if (!IsOrderedInterval(source)) return CreateLane(detail, names[index], null, null, false, false, text);
            var from = source.ExaminedFromUtc!.Value.ToUniversalTime();
            var to = source.ExaminedToUtc!.Value.ToUniversalTime();
            var start = window.DisplayStartUtc!.Value;
            var end = window.DisplayEndUtc!.Value;
            double left;
            double right;
            if (window.SpanTicks <= 0)
            {
                if (from > start || to < start) return CreateLane(detail, names[index], null, null, true, true, text);
                left = right = 0.5;
            }
            else
            {
                left = window.Position(from);
                right = window.Position(to);
                if (to < start || from > end) return CreateLane(detail, names[index], null, null, true, true, text);
            }
            return CreateLane(detail, names[index], left, right, true, false, text);
        }).ToArray();
    }

    public static string FormatExactInterval(DateTimeOffset startUtc, DateTimeOffset endUtc, CultureInfo culture) =>
        FormatLocalInterval(startUtc.ToLocalTime(), endUtc.ToLocalTime(), culture) +
        " · UTC " + startUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) +
        " — " + endUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static string FormatLocalInterval(DateTimeOffset startLocal, DateTimeOffset endLocal, CultureInfo culture) =>
        startLocal.ToString("g", culture) + " UTC" + startLocal.ToString("zzz", CultureInfo.InvariantCulture) +
        " — " + endLocal.ToString("g", culture) + " UTC" + endLocal.ToString("zzz", CultureInfo.InvariantCulture);

    private static bool IsOrderedInterval(SourceCoverage source) => source.ExaminedFromUtc is { } from &&
        source.ExaminedToUtc is { } to && from.ToUniversalTime() <= to.ToUniversalTime();

    private static HealthCoverageLanePresentation CreateLane(CoverageDetailPresentation detail, string name,
        double? start, double? end, bool validInterval, bool outsideDisplayWindow,
        FaultWitness.Localization.LocalizationService text)
    {
        var interval = validInterval
            ? FormatExactInterval(detail.Source.ExaminedFromUtc!.Value, detail.Source.ExaminedToUtc!.Value, text.Culture)
            : text.Get("IntervalUnknown");
        var localInterval = validInterval ? FormatLocalInterval(detail.Source.ExaminedFromUtc!.Value.ToLocalTime(),
            detail.Source.ExaminedToUtc!.Value.ToLocalTime(), text.Culture) : text.Get("IntervalUnknown");
        if (outsideDisplayWindow) localInterval = text.Format("HealthCoverageOutsideWindow", localInterval);
        var accessible = name + " · " + detail.State + " · " + interval + " · " + detail.Help;
        var state = detail.Source.State;
        return new HealthCoverageLanePresentation(detail, name, detail.State, localInterval, accessible, start, end, validInterval,
            validInterval && state == CoverageState.Complete,
            validInterval && state == CoverageState.Partial,
            validInterval && state == CoverageState.Unavailable,
            validInterval && state == CoverageState.AccessDenied,
            validInterval && state == CoverageState.NotSupported,
            !validInterval,
            outsideDisplayWindow);
    }

    private static HealthTimelineMarkerClusterPresentation CreateCluster(List<HealthTimelineMarkerPresentation> markers) =>
        new(markers.Average(marker => marker.Position), markers.Count, markers.Select(marker => marker.IncidentId).ToArray());
}
