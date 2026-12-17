namespace FaultWitness.Core;

public enum DumpOrigin { Application, Kernel, LiveKernel }
public enum DumpFormat { Unknown, Application, Kernel, LiveKernel }
public enum DumpReadStatus { Read, Unsupported, Corrupt, TooLarge, Missing, AccessDenied, Unavailable, TimedOut, Cancelled }
public enum DumpAssociation { Candidate, SharedCandidate, Confirmed, Unrelated }
public enum DumpArchitecture { X86, X64, Arm, Arm64 }

public sealed record DumpArtifact(Guid Id, string Path, DumpOrigin Origin, bool IsShared = false);

public sealed record DumpModule(string Name, ulong BaseAddress, uint Size, Version? Version, uint PeTimestamp);
public sealed record DumpExceptionRecord(uint Code, ulong Address, uint ThreadId);

public sealed record DumpMetadata(DateTimeOffset? Timestamp, ulong Flags, uint? ProcessId,
    DateTimeOffset? ProcessStart, DumpArchitecture? SystemArchitecture, DumpArchitecture? ProcessArchitecture,
    DumpExceptionRecord? Exception, IReadOnlyList<DumpModule> Modules, bool HasModuleList, bool HasThreadList,
    bool HasMemoryStreams)
{
    public DumpModule? FindExceptionModule()
    {
        if (Exception is null) return null;
        // A malformed or unusual module map can contain overlapping ranges.
        var matches = Modules.Where(module => Exception.Address >= module.BaseAddress &&
            Exception.Address - module.BaseAddress < module.Size).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}

public sealed record DumpInspection(Guid ArtifactId, DumpFormat Format, DumpReadStatus Status,
    DumpAssociation Association = DumpAssociation.Candidate, DumpMetadata? Metadata = null);

public interface IDumpInspector
{
    Task<DumpInspection> InspectAsync(Incident incident, DumpArtifact artifact, CancellationToken cancellationToken);
}
