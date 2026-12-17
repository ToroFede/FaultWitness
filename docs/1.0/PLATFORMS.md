# Desktop platforms

Each portable package includes its own runtime. The initial Windows x64 build and the additional experimental builds use the same application revision. The newer archives identify the revision of their updated instructions separately in `manifest.json`. Refer to the [release page](https://github.com/ToroFede/FaultWitness/releases/tag/v1.0.0-public-preview.1) for the available downloads and checksums. These builds are unsigned by the publisher. macOS packages are not notarized. Keep platform protections enabled and stop if launch is blocked.

| Target | RID | Diagnostic sources | Desktop backend | Validation scope |
| --- | --- | --- | --- | --- |
| Windows 11, Intel or AMD | `win-x64` | System and Application event logs, WER archives, Reliability records, and local dump metadata. SetupAPI and Windows Update event history. | Win32 | Archive assembled, extracted and hash-checked. The extracted x64 launcher and desktop executable completed native startup and synthetic report review in separate profiles. See the validation record for the tested revisions. |
| Windows 11, ARM64 | `win-arm64` | The Windows providers are included. | Win32 | Windows 11 ARM64 runner. Check executable architecture, synthetic import, reopen and summary export. |
| Linux, x64 | `linux-x64` | Accessible systemd journal records from `systemd-coredump`. | X11, including XWayland on Wayland desktops | Ubuntu 24.04 with Xvfb. Check native startup, imports and export. Live journal coverage remains open. |
| Linux, ARM64 | `linux-arm64` | The same journal provider. | X11 or XWayland | Ubuntu 24.04 with Xvfb. Check native startup, imports and export. Live journal coverage remains open. |
| macOS, Intel | `osx-x64` | Accessible crash reports (`.ips`, type 309) in the user and system `Library/Logs/DiagnosticReports` folders. | Native macOS backend | macOS 15. Check native startup, LaunchServices, imports and export. Finder quarantine behavior and live collection remain open. |
| macOS, Apple silicon | `osx-arm64` | The same crash report provider. | Native macOS backend | macOS 15. Check native startup, LaunchServices, imports and export. Finder quarantine behavior and live collection remain open. |

The release validation record identifies the exact build revision, native launches and outstanding tests. FaultWitness uses Avalonia’s default X11 backend on Linux. Native Wayland, CachyOS and SteamOS Desktop have no recorded validation. [Avalonia desktop backends](https://docs.avaloniaui.net/docs/platform-specific-guides/linux)

## Collection and feature limits

- Windows inventory includes hardware, RAM, active display configuration, power and gaming settings, selected security features, relevant drivers, Windows CBS updates, registered desktop applications, services and common startup registrations. Display and security fields depend on driver, API and permission availability. Per-display VRR and XMP/EXPO profiles remain unavailable. The preview cannot configure capture of future crashes. Local minidump inspection reads selected application metadata. Kernel and LiveKernel dumps can be identified by format. Stack, symbol, raw memory and kernel analysis are unavailable. [Earlier capture builds](../capture-next-crash-security.md)
- Linux uses `/usr/bin/journalctl` under the current account and reads selected metadata fields. The journal must be available and readable. File retention, permissions and collection limits can leave gaps. Raw core files are outside the collector’s scope.
- macOS reads the report’s capture time and selected crash metadata. Unified Log, raw dumps and symbolication are outside the collector’s scope.
- Linux inventory reads bounded CPU and memory entries under procfs, kernel release and selected sysfs fields for the product, board and firmware. A Device Tree model is a fallback when a DMI product name is unavailable. Kernel memory totals may differ from physically installed RAM. The .NET processor count can reflect process limits.
- On macOS, named read-only sysctl queries cover the OS build, processor model, core counts, physical memory and hardware model. A failed field stays unavailable or indicates access denial. These partial inventories omit application catalogs, service and startup lists, and per-monitor capabilities. The native checks require a readable OS build and a positive memory value. Device and vendor coverage varies.
- Linux and macOS report OS and process architectures. Both support local incident analysis, recurrence, scan history, report export and bounded storage inspection. Native OS change history and reversible settings maintenance are currently Windows-specific.
- All targets can import supported FaultWitness JSON or ZIP reports, crash `.ips` reports and systemd crash journal JSON Lines (`.jsonl`). Windows can also import supported `.evtx` and `.wer` files. An imported report describes the machine that produced it.

## Run the archive

1. Compare the archive’s SHA-256 with the line for its filename in `SHA256SUMS-all` (or its individual `.sha256` file in a local build). On Windows use `Get-FileHash -Algorithm SHA256 -LiteralPath <archive>`. On Linux run `sha256sum <archive>` in the archive directory. On macOS use `shasum -a 256 <archive>`. Checksums verify package bytes. Publisher signing and notarization are separate from archive verification.
2. Extract the entire ZIP on Windows or tar.gz on Linux and macOS into a fresh local directory. From the extracted `FaultWitness-<version>-<rid>` folder, use the matching entry point.

   | Target | Entry point |
   | --- | --- |
   | Windows | Run `.\FaultWitness.exe`. On x64 the launcher needs the adjacent `app/` directory. On ARM64 the desktop executable is at the archive root. |
   | Linux | Run `./FaultWitness` from a graphical session with an X display. Debian and Ubuntu use `libx11-6`, `libice6`, `libsm6` and `libfontconfig1`. [Avalonia Linux dependencies](https://docs.avaloniaui.net/docs/supported-platforms) |
   | macOS | Open `FaultWitness.app` in Finder or run `open ./FaultWitness.app`. A build without publisher signing or notarization may be blocked by local policy. |

## Verify on a native runner

Use a disposable machine or VM and a standard account. Record the archive SHA-256, OS version, CPU architecture and actual desktop session. On Linux record whether the application used X11, XWayland or Xvfb.

- **Source build on Linux or macOS.** From the checkout, run `python3 scripts/validation/portable-smoke.py`. It needs the native .NET 10 SDK, Python 3.9 or later and a graphical session. Linux can use `xvfb-run` with `xauth` when no `DISPLAY` is set. The script runs the portable synthetic tests, publishes for the host RID, opens a synthetic report and verifies Markdown export and clean exit. The opt-in workflow covers Ubuntu 24.04 x64 and ARM64, and macOS 15 Apple silicon and Intel. See `scripts/validation/portable-smoke.py` and `.github/workflows/portable-smoke.yml` in the source tree.
- **Extracted package.** Run the matching command below from the extracted directory. Replace the profile and fixture paths with absolute local paths on the runner. Find an incident, open its detail, export a report, close and reopen using the same profile, then check History. The profile override relocates application data. Use the report import path to exercise the app with synthetic data.

```powershell
# Windows PowerShell
$env:FAULTWITNESS_DATA_DIRECTORY = 'C:\Test\FaultWitness-profile'
.\FaultWitness.exe --review 'C:\Test\events.json'
```

```sh
export FAULTWITNESS_DATA_DIRECTORY=/absolute/path/to/new-profile
./FaultWitness --review /absolute/path/to/events.json                              # Linux
./FaultWitness.app/Contents/MacOS/FaultWitness --review /absolute/path/to/events.json # macOS
```

Generate the synthetic input from the source checkout. Replace the final argument with a path on the runner. Use `python` if that is the Python 3 executable on Windows.

```sh
python3 -c "import json,pathlib,runpy,sys; pathlib.Path(sys.argv[1]).write_text(json.dumps(runpy.run_path('scripts/validation/portable-smoke.py')['synthetic_records']()), encoding='utf-8')" "<absolute-path-to-fixture.json>"
```

For an automated report check on the extracted package, pass `--review-smoke "<absolute-path-to-fixture.json>" "<absolute-profile-path>/review.md"` to the desktop executable. On Windows x64, use `.\app\FaultWitness.exe` to receive the desktop process’s exit code. Use the root launcher for the separate interactive launch check. Expect exit code zero and a new Markdown file containing event codes #11 and #309. Both synthetic process names and record IDs must be absent.

## Trial observation in preview 5

The guided clock works independently of process metadata. Windows can query a newly launched matching application and inspect its version and exit status under ordinary user permissions. Very short runs, launchers that replace themselves, simultaneous matches and denied access can prevent a reliable observation. On Linux and macOS the observer uses names and start times where permitted. It leaves the version and the exit code of an unrelated process unknown. Native testing outside Windows x64 remains open. A Windows Display 4101 comparison requires measured System channel coverage across each trial.
