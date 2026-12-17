# FaultWitness

**1.0 Preview 1 · Windows 11, Linux and macOS**

[Download the portable preview](https://github.com/ToroFede/FaultWitness/releases/tag/v1.0.0-public-preview.1) · [Examples and feedback](docs/1.0/PREVIEW.md) · [Privacy](docs/1.0/PRIVACY.md)

An app closed yesterday evening. You remember roughly when, but you never saw an error code. Open **Find a problem**, choose the symptom and select the evening shortcut. FaultWitness looks for incidents near that time. Open a match to see the recorded process, the evidence behind it, any similar occurrences and a check that could narrow the explanation.

FaultWitness runs offline, without an account or telemetry. Every archive includes its runtime. The original Windows 11 x64 download is joined by experimental Windows ARM64, Linux and macOS builds. None carries a publisher signature. The macOS packages are not notarized. The preview does not install a service or request elevation.

## Finding the next step

After a scan, **Guided** highlights an incident and explains what the evidence can support. Open the suggested check to see the sequence or compare crashes. **Technical** keeps individual records, intervals and filters available. A separate application check lets you compare sessions before and after a change. Resume it from Home. Recording and reading local logs are separate choices.

If you already changed a setting, choose **Yes, start tracking now**. Keep the current settings. The original crash identifies the problem but provides no record of uneventful use. If you have yet to make the change, begin with a normal trial, check its records and log one change. Repeat only if safe.

Choose **Check trial logs** to select a saved interval and review the sources before granting access. Reading again updates the existing trial. A later report may change the result. A quiet trial alone cannot establish that a change worked.

Use **Find a tool** (Ctrl+K or ⌘K) to search by task. In System, request the inventory when ready. Each device has its own summary. When reviewing an imported report, use its search and export controls to stay within the supplied records.

## Quick start

1. Compare the archive with its entry in `SHA256SUMS-all`. Extract the **whole** archive to a new directory. Keep normal operating system protections enabled.
2. On Windows, open **FaultWitness.exe** in the top-level folder as a standard user. On Linux run `./FaultWitness` in the extracted directory. On macOS open **FaultWitness.app**. If the OS blocks launch, stop. See [platform requirements](docs/1.0/PLATFORMS.md) for architectures, libraries and launch restrictions.
3. Choose **Find a problem** for a remembered time. Set the date, local time and window. The application name is optional. For a broader search, choose a recent period or a custom interval of up to 90 days.
4. Check the source coverage before drawing conclusions. A gap means there may be records the app could not examine. Open the timeline table for the exact interval and its sources.
5. Open an incident. Check the facts first, then the interpretation, remaining uncertainty and next step. Press **Esc** to return. Use **Ctrl+F** or **⌘F** to search and **Ctrl+O** or **⌘O** to choose files.

### Try a separate profile

This Windows PowerShell example runs from the extracted folder. The variable applies to the current shell and its children. Close the shell after testing.

```powershell
$env:FAULTWITNESS_DATA_DIRECTORY = Join-Path $env:TEMP ("FaultWitness-" + [guid]::NewGuid().ToString("N"))
.\FaultWitness.exe
```

A separate profile isolates preferences, history and journals. A local analysis still reads the host's available diagnostic sources. To work with a sample, import a trusted synthetic report or pass `--review` followed by its absolute path. The search by time then uses the imported observations. Choose a recent local analysis explicitly to switch back.

Open a local application crash or hang to follow it over time. Start a guided trial or choose a separate, time-limited observation of a new instance. Record a change, repeat the activity and check the local sources for those intervals. Resume from **History**. A short run or a missing log leaves the outcome open. [What is stored](docs/1.0/PRIVACY.md#following-one-local-problem) · [Trial and upgrade instructions](docs/1.0/RELEASE.md#following-a-problem)

## What to look for

- **Overview** highlights the highest-priority recent incident. Technical view adds counts, filters, severity distribution and coverage. Changing the next scan period leaves the displayed observations intact.
- **Compare both crashes** shows versions, modules and exception codes for compatible Windows records in the same report. A changed version can be compared without assigning a shared cause. A single-incident export keeps its original scope.
- **Health** groups incidents by family. A recurring signature needs matching evidence across separate occurrences. Multiple records of one crash count once. Expand a row to compare occurrences against the source timeline.
- **System** presents available configuration and diagnostic readiness. On Windows, request a software inventory when needed. A driver date alone cannot establish when it was installed.
- **Storage** measures a folder you select. It distinguishes file lengths from allocated blocks and reports omissions. **Maintenance** reviews FaultWitness data. Its only file operation is a reversible rename of a verified duplicate settings file on Windows. The operation frees zero bytes.

## Privacy and exports

Open one incident for a focused summary. Review the content before copying or saving it. The default **Minimal summary** keeps the diagnosis, limits and next check. It omits process names, report identifiers, computer inventory, precise times and update history. The same choice applies to Markdown, HTML, JSON and both files inside a ZIP.

For private reanalysis choose **Detailed report** explicitly, then save JSON or ZIP. These files can contain names, versions, times and other identifying details even with redaction. Avoid posting them in an issue. The command line also requires `--detailed` to opt in.

See [data and retention](docs/1.0/PRIVACY.md) and [private security reporting](SECURITY.md).

## Upgrading and building

Read the [release notes and rollback guide](docs/1.0/RELEASE.md) before opening an existing profile. The self-contained packages include the runtime. Building from source needs the .NET 10 SDK. On Windows, run from a clean checkout.

```powershell
dotnet restore FaultWitness.slnx --locked-mode -p:NuGetAuditMode=all
dotnet build FaultWitness.slnx -c Release --no-restore
./scripts/validation/Test-LocalPreview.ps1 -Run preflight
./scripts/Build-PublicPreview.ps1
```

The last two commands use fresh output directories. For native Unix validation, see the [runner instructions](docs/1.0/PLATFORMS.md). Building all archives from Windows requires PowerShell 7, Python 3.12 or later and MSVC x64. Run `./scripts/Build-DesktopPackages.ps1` with a fresh `-OutputRoot`. Cross-publishing validates the contents. Each platform still needs its own startup and collection checks.

## License

FaultWitness is distributed under the [MIT license](LICENSE). Keep the [third-party notices](THIRD-PARTY-NOTICES.txt), component licenses, dependency inventory and software bill of materials with redistributed packages.
