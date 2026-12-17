using System.Reflection;
using FaultWitness.Core;

namespace FaultWitness.Core.Tests;

public sealed class ReleaseIdentityTests
{
    [Fact]
    public void IdentityUsesParseableAssemblyVersionAndInformationalBuild()
    {
        Assert.Equal("1.0.0-public-preview.1", ReleaseIdentity.Product);
        Assert.Equal("1.0 Preview 1", ReleaseIdentity.Label);
        Assert.Equal("FaultWitness", ReleaseIdentity.Name);
        Assert.True(Version.TryParse(ReleaseIdentity.Assembly, out var assemblyVersion));
        Assert.Equal(new Version(1, 0, 0, 0), assemblyVersion);
        Assert.StartsWith("1.0.0", ReleaseIdentity.Build, StringComparison.Ordinal);
        Assert.StartsWith("FaultWitness 1.0.0", ReleaseIdentity.Display, StringComparison.Ordinal);
        Assert.Equal(ReleaseIdentity.Build, typeof(ReleaseIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    [Fact]
    public void JournalSchemaRemainsIndependentOfProductVersion()
    {
        var entry = new CaptureJournalEntry(Guid.NewGuid(), CaptureOperation.ConfigureApplicationCrashDump, "demo.exe", DateTimeOffset.UtcNow, false,
            new LocalDumpState(false), new LocalDumpState(true));
        Assert.Equal(1, entry.SchemaVersion);
        Assert.Equal(ReleaseIdentity.Assembly, entry.AppVersion);
    }
}
