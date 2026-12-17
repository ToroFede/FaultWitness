using FaultWitness.App.Presentation;
using FaultWitness.Localization;
using FaultWitness.Platform.Disk;

namespace FaultWitness.UI.Tests;

public sealed class ProfileCategoryTests : IDisposable
{
    private static readonly long[] ExpectedSizes = [2, 3, 8, 6, 5, 6, 7];
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("fw-categories-");

    private string Child(string name) => Path.Combine(folder.FullName, name);

    [Fact]
    public void MetadataOnlyBreakdownCountsKnownProfileFilesWithoutOpeningContents()
    {
        const string temporary = "settings.json.1234567890abcdef1234567890abcdef.tmp";
        File.WriteAllText(Child("faultwitness.db"), "db");
        File.WriteAllText(Child("faultwitness.db-wal"), "wal");
        File.WriteAllText(Child("settings.json"), "settings");
        File.WriteAllText(Child(temporary), "recent");
        File.WriteAllText(Child(SettingsMaintenance.Temporary), "older");
        File.SetLastWriteTimeUtc(Child(SettingsMaintenance.Temporary), DateTime.UtcNow.AddDays(-8));
        File.WriteAllText(Child(temporary + ".faultwitness-parked"), "parked");
        File.WriteAllText(Child("faultwitness-maintenance.v1"), "journal");
        File.WriteAllText(Child("unknown.tmp.faultwitness-parked"), "ignored");
        File.WriteAllText(Child("faultwitness.db-shm"), "ignored");

        var summary = ProfileFootprint.Inspect(folder.FullName, out var rows);
        Assert.Equal(new ProfileFootprint(5, 1, 5, false), summary);
        Assert.Equal(7, rows.Count);
        Assert.All(rows, item =>
        {
            Assert.Equal(1, item.Count);
            Assert.True(item.Allocated >= 0);
        });
        Assert.Equal(ExpectedSizes, rows.Select(row => row.Logical));
        Assert.Equal("settings", File.ReadAllText(Child("settings.json")));
        Assert.Equal("journal", File.ReadAllText(Child("faultwitness-maintenance.v1")));
    }

    [Fact]
    public void UnsafeCategoryIsUnknownAndAllLocalesPreserveTheDistinction()
    {
        Directory.CreateDirectory(Child("settings.json"));
        var summary = ProfileFootprint.Inspect(folder.FullName, out var rows);
        Assert.True(summary.Partial);
        Assert.DoesNotContain(rows, row => row.Category == ProfileCategory.ActiveSettings);
        foreach (var culture in new LocalizationService().SupportedCultures)
        {
            var labels = new DiskPresentation(culture);
            var view = labels.ProfileRows(rows).ToArray();
            Assert.Equal(7, view.Length);
            Assert.All(view, row => Assert.False(string.IsNullOrWhiteSpace(row.AccessibleName)));
            Assert.Equal("—", view.Single(row => row.Name == labels["ActiveSettings"]).Logical);
            Assert.Equal("0 B", view.Single(row => row.Name == labels["HistoryDatabase"]).Logical);
        }
    }

    public void Dispose() => folder.Delete(true);
}
