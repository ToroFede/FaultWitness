# Privacy in FaultWitness Desktop

FaultWitness analyzes data locally. It requires no account and does not automatically send diagnostics to a support service. Anyone with access to your profile, backups, clipboard or saved reports may see sensitive information. Use a private local folder and review sync settings before investigating a shared computer.

## What the app reads

| When | Data involved |
| --- | --- |
| Run an analysis | Available Windows events, error reports, crash file metadata and system changes, Linux systemd journal records, or macOS diagnostic reports. Times, applications, modules, identifiers, paths and messages can identify people. |
| Import files or inspect a dump | Selected reports and event records, or local Windows dump data for inspection. An import may describe someone else's computer. The original files stay in place. |
| Check a trial | After you choose an interval and allow reading, Windows checks Application and System and searches local WER folders. Reports can be parsed to find the original event time even if the file arrived later. Only timed events in the interval enter the check. Linux uses journal entries and macOS uses diagnostic reports. This check skips inventory, automatic repairs, dump inspection and scan history writes. |
| Request System information or check readiness | Available hardware, display, driver, software and service details, source accessibility and diagnostic settings. Coverage varies by platform and permissions. |
| Request volumes or measure a folder | Capacity and available space, or names, relative paths, file identities and sizes in the selected tree. Measurement reads metadata only, up to 50,000 entries. Leaving Storage clears the displayed results and filters. |

## Where data stays

The default profile is the `FaultWitness` folder under the operating system's [local application data directory](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Environment.GetFolderPathCore.Unix.cs).

| System | Usual location |
| --- | --- |
| Windows | `%LOCALAPPDATA%\FaultWitness` |
| Linux | `$XDG_DATA_HOME/FaultWitness` or `~/.local/share/FaultWitness` |
| macOS | `~/Library/Application Support/FaultWitness` |

`FAULTWITNESS_DATA_DIRECTORY` overrides the profile. It does not isolate system logs, change Windows crash capture destinations or redirect files you save separately.

- **Settings** in `settings.json` include language, appearance, window state, analysis period and retention. Interrupted saves can leave temporary copies.
- **History** in `faultwitness.db` includes local and imported scan times, coverage, counts, incident signatures, findings, rule versions and selected change summaries. An import fingerprint helps recognize repeated input. Reopening the same normalized import under the same rules refreshes its retention period. Imported history is excluded from local recurrence.
- **Retention** defaults to 30 days from saving. Positive retention runs cleanup on history saves and loads. Setting it to zero stops new history entries and automatic pruning. Clear existing history separately. SQLite may create temporary journal or companion files. FaultWitness adds no profile encryption.

## Capture and maintenance

Preview 1 excludes the elevated helper and cannot configure or restore system-wide crash collection. If you enabled [capture in an earlier build](../capture-next-crash-security.md), restore the previous policy in that build before moving profiles. Restoring it leaves any existing dumps in place. Dumps can contain credentials and document contents.

In those earlier builds the SQLite capture journal records the target name, times, previous and requested settings, checks, outcome and rollback information. On journal writes, eligible completed entries older than 90 days can be pruned beyond the newest 500. Pending, recovery and certain failed actions can remain longer.

Maintenance preview estimates database and write-ahead log size and counts temporary settings files named `settings.json.<32 hex digits>.tmp` or `settings.json.tmp` at least seven days old. These counts are metadata only and may be partial. A separate check validates at most 64 candidate copies against the saved settings. Recovery of a parked copy takes priority.

The profile preview checks metadata for known database and write-ahead log names, active settings, recent and old temporary settings, parked copies and the recovery journal. Logical and allocated bytes have different meanings. Neither number is a promise of disk space recovered. The action preview separately verifies the content and identity of a possible settings duplicate.

Only Windows offers a confirmed rename of an eligible duplicate at least seven days old. Parking and restoring free no space. Parking appends `.faultwitness-parked` to the original name. Keep it with `faultwitness-maintenance.v1` for recovery. This journal stores time, direction, size, outcome and a combined SHA-256 fingerprint of folder and file identity, modification time, content and any generated filename. It holds up to 1,024 records without automatic rotation. A missing, incompatible or full journal can prevent recovery. A fingerprint cannot protect against deliberate rewriting of both files.

## Clearing and sharing

Clearing history removes scan and incident rows, current results and the follow-up investigation, including its trials. Settings, recovery journals, parked copies, operating system records, imports, dumps, exports, clipboard history and backups remain. Close the app before manually removing reviewed profile files. Check other copies separately. Deletion does not guarantee forensic erasure.

Copy and Save use the selected report level. A minimal summary shares incident categories, public event and error codes, diagnostic statements and source coverage. These can still reveal what went wrong. It excludes the raw records, update and program lists, process identifiers, machine configuration, app names and exact dates. Minimal JSON and ZIP are summaries. They cannot reconstruct a scan.

Choose a detailed report explicitly for private review or reanalysis. Redaction of recognized fields does not guarantee anonymity. Application names, versions, timestamps, identifiers, nearby system changes and unusual text can reveal identity. Review the file, including both `support-summary.md` and `events.json` in a ZIP. Raw dump bytes are excluded. Share only necessary details through a trusted channel. Clipboard history and sync can retain copies.

If you disclose a sensitive report, restrict access, contact recipients to request removal and follow your incident response process. Use the [security reporting guidance](../../SECURITY.md) for suspected vulnerabilities. Never post raw dumps or identifiable logs publicly.

## Following one local problem

Following a problem starts only after confirmation on an eligible local incident. The case is independent of report imports. A guided trial uses the clock and the answers you select. A separate command can watch for a new instance of the chosen executable for up to 30 minutes. It checks matching processes every two seconds. On Windows a limited query and synchronization handle allows the observer to read start time, check local file version where available and notice exit. No memory read, injected code, keyboard capture or background service is required. The observer stops on cancellation, navigation or application exit. Review and save the trial explicitly.

With positive retention, `follow-up.json` holds one investigation. It includes the application basename, platform, category, dates, choices about symptoms and changes, trial duration and outcome, version when available, coverage flags, signal indicators and hashed matching fields. Hashes can be recognizable. Protect this folder like a diagnostic report. Its lifetime is measured from the start of the investigation. Expiry is enforced when reading or saving the case. A power loss during a write can leave a temporary case file. Loading or deleting an investigation removes these temporary files. Only the committed case can be opened. Choose **End and remove investigation** to remove the case, or clear application data. Retention zero removes the saved case and keeps new trials in memory. Turning saving back on does not silently persist an ongoing in-memory case.

The local recheck uses the analysis interval you choose. Display warnings refer only to covered Windows System log windows. An already inspected dump may establish that a module was present at a failure. The observer does not enumerate modules in other processes. No personal note, trial record or observer reading is added to exported event records or the support summary. The underlying incident may independently name the application and its version. The recent history summary stores a rule version and conclusion identifier. A selected-only support summary may describe the conclusion from a broader comparison, without the peer record. Review this text as well as the events before sharing.

The investigation may retain the first matching System event time and event ID for a trial. Turning off saving requires confirmation if a saved investigation is affected. Once removed from disk, the current case is available until you end it or close the application. Later changes to retention do not recover deleted evidence. Imported events cannot start a local investigation. The copy command in the export view follows the selected preview format.
