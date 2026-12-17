using System.Text.Json;
using System.Text.Json.Serialization;
using FaultWitness.Core;

namespace FaultWitness.Storage;

/// <summary>A single opt-in investigation, isolated from report interchange and scan history.</summary>
public sealed class FollowUpStore
{
    private const int FileLimit = 1024 * 1024;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new() { MaxDepth = 12, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private readonly string root;
    private readonly string path;
    private readonly TimeProvider clock;

    public FollowUpStore(string profileRoot, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(profileRoot)) throw new ArgumentException("Expected an absolute profile path.", nameof(profileRoot));
        root = Path.GetFullPath(profileRoot);
        if (OperatingSystem.IsWindows() && root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Expected a local profile.", nameof(profileRoot));
        path = Path.Combine(root, "follow-up.json");
        this.clock = clock ?? TimeProvider.System;
    }

    public async Task<FollowUpCase?> LoadAsync(int retentionDays, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(root)) return null;
            CheckDirectory();
            RemoveInterruptedWrites();
            if (!File.Exists(path)) return null;
            if (retentionDays <= 0) { File.Delete(path); return null; }
            var file = new FileInfo(path);
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length is <= 0 or > FileLimit) return null;
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var document = await JsonSerializer.DeserializeAsync<LocalFile>(stream, Options, token).ConfigureAwait(false);
            if (document?.Version is not (1 or 2) || !Valid(document.Case)) return null;
            var retained = Retained(document.Case, retentionDays);
            if (retained is null) File.Delete(path);
            else if (!ReferenceEquals(retained, document.Case)) await WriteAsync(retained, token).ConfigureAwait(false);
            return retained;
        }
        catch (JsonException) { return null; }
        finally { Gate.Release(); }
    }

    public async Task SaveAsync(FollowUpCase item, int retentionDays, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            CheckDirectory();
            if (retentionDays <= 0) { RemoveFile(); return; }
            if (!Valid(item)) throw new ArgumentException("Invalid follow-up data.", nameof(item));
            var retained = Retained(item, retentionDays);
            if (retained is null) { RemoveFile(); return; }
            Directory.CreateDirectory(root);
            CheckDirectory();
            await WriteAsync(retained, token).ConfigureAwait(false);
        }
        finally { Gate.Release(); }
    }

    public async Task DeleteAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try { CheckDirectory(); RemoveFile(); }
        finally { Gate.Release(); }
    }

    private void RemoveFile()
    {
        if (!Directory.Exists(root)) return;
        File.Delete(path);
        RemoveInterruptedWrites();
    }

    private void RemoveInterruptedWrites()
    {
        foreach (var candidate in Directory.EnumerateFiles(root, "follow-up.*.tmp"))
        {
            var name = Path.GetFileName(candidate);
            if (name.Length == "follow-up.".Length + 32 + ".tmp".Length &&
                Guid.TryParseExact(name.AsSpan("follow-up.".Length, 32), "N", out _))
                File.Delete(candidate);
        }
    }

    private void CheckDirectory()
    {
        for (var directory = new DirectoryInfo(root); directory != null; directory = directory.Parent)
        {
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected linked profile directory.");
        }
    }

    private FollowUpCase? Retained(FollowUpCase item, int days)
    {
        var cutoff = clock.GetUtcNow().AddDays(-Math.Clamp(days, 1, 365));
        if (item.CreatedUtc < cutoff) return null;
        if (item.Sessions.All(s => s.StartUtc >= cutoff) && item.Occurrences.All(o => o.AtUtc >= cutoff)) return item;
        return item with { Sessions = item.Sessions.Where(s => s.StartUtc >= cutoff).ToArray(),
            Occurrences = item.Occurrences.Where(o => o.AtUtc >= cutoff).ToArray() };
    }

    private async Task WriteAsync(FollowUpCase item, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new LocalFile(2, item), Options);
        if (bytes.Length > FileLimit) throw new InvalidDataException("Investigation exceeds local storage limit.");
        var temp = Path.Combine(root, $"follow-up.{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temp, options))
            {
                await stream.WriteAsync(bytes, token).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static bool Valid(FollowUpCase? item)
    {
        if (item is null || !Enum.IsDefined(item.TechnicalSource) || item.TechnicalSource == SourceType.Imported ||
            item.ChannelKey != null && !Digest(item.ChannelKey) || item.Fingerprint == null || !FollowUpCase.ValidAppName(item.AppName) ||
            item.Platform is not ("Windows" or "Linux" or "macOS") ||
            item.Category is not (IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang) ||
            !Digest(item.SignatureKey) || !Enum.IsDefined(item.Declaration) || item.Sessions is not { Count: <= 512 } ||
            item.Changes is not { Count: <= 128 } || item.Occurrences is not { Count: <= 2048 }) return false;
        var fp = item.Fingerprint;
        if (new[] { fp.Module, fp.ModuleVersion, fp.Code, fp.Offset, fp.Bucket, fp.AppVersion, fp.AppPathKey, fp.ImageTimestamp }
            .Any(s => s != null && !Digest(s))) return false;
        var previous = item.CreatedUtc;
        foreach (var change in item.Changes)
        {
            if (change == null || change.AtUtc < previous || !Enum.IsDefined(change.Kind)) return false;
            previous = change.AtUtc;
        }
        previous = DateTimeOffset.MinValue;
        foreach (var session in item.Sessions)
        {
            if (session == null || session.StartUtc < previous || session.EndUtc <= session.StartUtc ||
                session.EndUtc - session.StartUtc > TimeSpan.FromDays(1) ||
                !Enum.IsDefined(session.Scenario) || !Enum.IsDefined(session.Mode) || !Enum.IsDefined(session.Observation) ||
                !Enum.IsDefined(session.Declaration) || session.Signals is not { Count: <= 16 } ||
                session.Signals.Any(s => s == null || !Digest(s.IdentityKey) || !Enum.IsDefined(s.Kind) || !Enum.IsDefined(s.Source) ||
                    s.FirstSeenUtc is { } time && (!s.Present || time <= session.StartUtc || time > session.EndUtc)) ||
                session.AppVersion is { } v && (v.Length is 0 or > 32 || !v.All(c => char.IsAsciiDigit(c) || c == '.'))) return false;
            previous = session.EndUtc;
        }
        return item.Occurrences.All(o => o != null && o.EventId is not < 0 && Enum.IsDefined(o.Match) && (o.ReportKey == null || Digest(o.ReportKey)));
    }

    private static bool Digest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
    private sealed record LocalFile(int Version, FollowUpCase Case);
}
