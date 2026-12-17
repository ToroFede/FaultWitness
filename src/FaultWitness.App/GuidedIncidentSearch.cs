using FaultWitness.Core;

namespace FaultWitness.App;

public enum IncidentSymptom { Unknown, AppClosed, AppHung, Graphics, BlueScreen, Restart }

public sealed record GuidedIncidentMatch(IncidentRow Row, DateTimeOffset Timestamp);

public sealed record GuidedIncidentSearch(IncidentSymptom Symptom, string? Application, DateTimeOffset Time, int WindowMinutes)
{
    public bool HasApplication => Executable(Application).Length > 0;

    public IEnumerable<GuidedIncidentMatch> Find(IEnumerable<IncidentRow> rows)
    {
        var application = Executable(Application);
        var window = TimeSpan.FromMinutes(WindowMinutes);
        var matches = new List<GuidedIncidentMatch>();
        foreach (var row in rows.Where(row => MatchesSymptom(row.Incident)))
        {
            var incident = row.Incident;
            var records = incident.SourceEvents.Append(incident.AnchorEvent).DistinctBy(source => source.Id)
                .Where(source => source.Id == incident.AnchorEvent.Id || incident.Relations.Any(relation =>
                    relation.From == source.Id && relation.Kind is RelationKind.SameReport or RelationKind.SameSignature or RelationKind.DerivedFrom))
                .ToArray();
            if (application.Length > 0 && !records.Any(source =>
                string.Equals(Executable(source.Process), application, StringComparison.OrdinalIgnoreCase))) continue;
            // Prefer the anchor's occurrence time. A file write time alone says when the file changed.
            var timed = records.Where(source =>
                !string.Equals(source.Field("TimestampBasis"), "FileWriteTime", StringComparison.OrdinalIgnoreCase))
                .MinBy(source => source.Id == incident.AnchorEvent.Id ? TimeSpan.Zero : (source.TimestampUtc - Time).Duration());
            if (timed is not null && (timed.TimestampUtc - Time).Duration() <= window)
                matches.Add(new GuidedIncidentMatch(row, timed.TimestampUtc));
        }
        return matches.OrderBy(item => (item.Timestamp - Time).Duration());
    }

    private bool MatchesSymptom(Incident incident) => Symptom switch
    {
        IncidentSymptom.AppClosed => incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.Audio,
        IncidentSymptom.AppHung => incident.Category == IncidentCategory.ApplicationHang,
        IncidentSymptom.Graphics => incident.Category == IncidentCategory.Graphics,
        IncidentSymptom.BlueScreen => incident.Category == IncidentCategory.BugCheck,
        IncidentSymptom.Restart => incident.Category == IncidentCategory.BugCheck ||
            incident.Category == IncidentCategory.Power && incident.Findings.Any(finding => finding.Disposition == FindingDisposition.Significant),
        _ => true
    };

    private static string Executable(string? input)
    {
        var name = (input ?? string.Empty).Trim().Trim('"').Replace('\\', '/').Split('/')[^1];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
