using System.IO.Compression;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Platform;
using FaultWitness.Rules;

namespace FaultWitness.Windows.Tests;

public sealed class ReportInterchangeTests
{
    [Fact]
    public async Task SharedReportsRoundTripObservationsAndLimitControlOfTheReader()
    {
        var time = new DateTimeOffset(2026, 11, 16, 20, 14, 0, TimeSpan.Zero);
        var item = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", time, "Application",
            "Application Error", 1000, 0, IncidentSeverity.Medium, "RenderBench.exe", 10, "example.dll", null,
            new Dictionary<string, string> { ["AppVersion"] = "1.0.0.0", ["ModuleVersion"] = "2.3.4.5",
                ["ExceptionCode"] = "0x80000003", ["UserName"] = "SENTINEL", ["MachineName"] = "SENTINEL",
                ["Message"] = "SENTINEL@example.invalid", ["Account"] = "SENTINEL", ["Path"] = "/home/SENTINEL/d",
                ["Network"] = "10.80.90.10", ["Secret"] = "SENTINEL" },
            @"C:\Users\SENTINEL\![x](https://bad.invalid/) <img src='https://bad.invalid'/>", "SENTINEL");
        var analyzer = new IncidentAnalyzer(RuleCatalog.CreateDefault());
        var result = analyzer.Analyze(new([item], [new(SourceType.EventLog, CoverageState.Partial, time, time,
            "coverage.import_sample", "/Users/SENTINEL/log")]), time, time);
        var folder = Directory.CreateTempSubdirectory("report-proof-");
        try
        {
            var json = Path.Combine(folder.FullName, "report.json");
            var zip = Path.Combine(folder.FullName, "report.zip");
            // A summary cannot be mistaken for diagnostic records, even with no incidents.
            foreach (var scan in new[] { result, ScanResult.Empty(time) })
            {
                await File.WriteAllTextAsync(json, ReportExporter.ToJson(scan, new()));
                await ReportExporter.CreateSupportBundleAsync(zip, scan, new(), CancellationToken.None);
                foreach (var path in new[] { json, zip })
                {
                    var rejected = await ReportReader.ImportAsync(path, CancellationToken.None);
                    Assert.NotEmpty(rejected.Errors);
                    Assert.Empty(rejected.Batch.Events);
                }
            }

            var privacy = new ExportPrivacyOptions(IncludeRawXml: true, Detailed: true);
            await File.WriteAllTextAsync(json, ReportExporter.ToJson(result, privacy));
            await ReportExporter.CreateSupportBundleAsync(zip, result, privacy, CancellationToken.None);
            var contents = new List<string> { await File.ReadAllTextAsync(json), ReportExporter.ToMarkdown(result, privacy), ReportExporter.ToHtml(result, privacy) };
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    using var reader = new StreamReader(entry.Open());
                    contents.Add(entry.Name + await reader.ReadToEndAsync(CancellationToken.None));
                }
            }
            Assert.All(contents, content =>
            {
                Assert.DoesNotContain("SENTINEL", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("10.80.90.10", content, StringComparison.Ordinal);
                Assert.DoesNotContain("https://", content, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("1.0.0.0", content, StringComparison.Ordinal);
            });
            foreach (var path in new[] { json, zip })
            {
                var imported = await ReportReader.ImportAsync(path, CancellationToken.None);
                Assert.Empty(imported.Errors);
                var record = Assert.Single(imported.Batch.Events);
                Assert.Equal(item.Id, record.Id);
                Assert.Null(record.RawData);
                Assert.Equal(Assert.Single(result.Incidents).Signature, Assert.Single(analyzer.Analyze(imported.Batch, time, time).Incidents).Signature);
                Assert.Equal(CoverageState.Partial, Assert.Single(imported.Batch.Coverage).State);
            }
            var legacy = new { ProductVersion = "0.9.0-beta.4", Incidents = new[] { new { Events = new[] { new
                { item.TimestampUtc, item.Channel, item.Provider, item.EventId, item.Process, item.Fields, item.SourceReference } } } } };
            await File.WriteAllTextAsync(json, JsonSerializer.Serialize(legacy));
            Assert.Equal(SourceType.Imported, Assert.Single((await ReportReader.ImportAsync(json, CancellationToken.None)).Batch.Events).SourceType);
            await File.WriteAllTextAsync(json, """{"ProductVersion":"1","SchemaVersion":999,"Incidents":[]}""");
            Assert.NotEmpty((await ReportReader.ImportAsync(json, CancellationToken.None)).Errors);
        }
        finally { folder.Delete(true); }
    }
}
