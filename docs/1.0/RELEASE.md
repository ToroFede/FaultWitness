# FaultWitness 1.0 Preview 1

17 December 2026 · Windows 11, Linux and macOS · `v1.0.0-public-preview.1`

See [download and feedback](PREVIEW.md). The public version has a distinct identifier from the earlier internal preview series. The application cannot configure Windows crash capture. The default support summary omits identifiers, software inventory and extended change history. Use the detailed option explicitly when saving a private JSON or ZIP for reanalysis.

The incident detail distinguishes the selected pair of crashes from a larger group. It explains unhandled Windows callback exceptions and suggests when to watch for another occurrence. A regular trial must cover the relevant failure time to count as a comparison for a display warning. A trial awaiting a log check remains in the diary.

## Changes since preview 7

The guided result now offers a check for an isolated local crash. The original classification stays visible in the technical list. Imported reports cannot start a local investigation. Empty reports with missing sources offer a direct route to their coverage details.

An earlier crash establishes the identity to follow. It cannot provide a denominator. If the setting has already changed, start tracking now and leave the current configuration in place. A quiet trial without a comparable reference gives no estimate of the effect of the change.

Use **Check trial logs** to inspect one selected interval. The review stays on the current case. It does not create a new trial or replace the original analysis. An error recorded at the end of a trial belongs to that trial. At the exact instant of a change, it belongs to the preceding period. Late reports can correct a previous entry when the event time and identity are available.

For a comparison, use the same activity and observation mode. Each quiet trial must reach the first matching failure in a reference of similar length. The longer duration may be at most 1.25 times the shorter one. An early recurrence still counts. Process lifetime and timer duration cannot establish active use.

The following changes describe the internal milestones leading to this preview.

## Changes since preview 6

- Guided results lead to a short account of a restart or an application comparison. Technical detail remains available without collecting again. The result scope stays visible.
- Find a tool searches the available commands. Open it with Ctrl+K or ⌘K. Escape returns to the previous task.
- Home offers an eligible local app check and resumes an active investigation. In the display comparison, unverified launches cannot increase the measured sample. A warning after a failure is reported separately.
- System waits for an explicit inventory request. Device summaries keep monitors, adapters and storage devices separate. Device order does not establish a hardware connection.
- Body and secondary text start at 16 and 14 DIP. The visual checks in this preview cover selected layouts and keyboard paths. Assistive technology, field accuracy and native testing on the other platforms remain release gates.

## Changes in preview 6

- The investigation journal explains the denominator and why each trial was counted or set aside. A confirmed early recurrence counts even if the run was brief. A brief quiet run cannot establish a full observation.
- With comparable covered sessions, the investigation checks whether Windows recorded a display recovery before the first recorded failure and how often the same signal appeared in regular trials. Missing coverage remains unknown. Even a consistent association cannot establish the cause.
- Changing the comparison updates the evidence and suggested action. Imported episodes retain their external origin during reanalysis. A restart can lead directly to its timeline.
- Review what happens to a saved investigation before setting retention to zero. A case kept in memory will stay private if you turn saving back on.
- The overview separates the selected period from incident groups. The detail prepares part of the selected view while the list is visible.

## Changes since preview 4

- The selected incident now includes a short sequence of events, the reason for the comparison and a prioritized check. In a report with multiple matches, change the comparison without losing the search. An older version can supply evidence against an explanation based solely on a recent upgrade.
- The current detail, recent history and support summary share a versioned assessment. A single-incident summary can state what was learned from the full analysis while omitting the other episode. Open redacted JSON and ZIP reports separately to avoid pooling computers.
- The charts protect the labels of priority and selected intervals. Settings offers the full build identifier on demand. Large previews are prepared away from the interface thread.
- An optional follow-up compares similar trials around an intervention. See the instructions below and read the privacy notes before using it on a shared device.

## Changes since preview 3

The header keeps the priority from the incident list. In an unfiltered imported report with no higher priority items, a comparable pair can be opened from the overview. The context label stays visible. A comparison does not imply a recurring signature.

## Changes since preview 2

- Open a Windows application crash and choose **Compare both crashes** when another compatible occurrence is available. The comparison reads the analysis already on screen. Check the two local times and offsets before reviewing the differences. Use the source records to resolve conflicting fields.
- Read the time scale next to each incident chart. A calendar day and a fixed interval can collect different events. The total and a short sum show how the bars account for the selection.
- Check operating system, CPU and physical memory at the top of System when the provider supplies them. In Programs, a partial count is a lower bound. Enable source details to see where the values came from.

## Changes since preview 1

Search within a selection without widening the incident set. The active filter summary also appears on the overview. Clear it to review the full report. Choosing the next scan period leaves the displayed evidence unchanged. A keyboard round trip restores the selected row and scroll position. Settings now show the build identifier separately. The local profile preview distinguishes file categories from recoverable space. Linux and macOS provide additional read-only inventory fields where the OS supplies them. The schema and rule version are unchanged.

## Changes since the Windows beta

- Start from a symptom, a local time or an existing report. Choose the earlier or later occurrence of a repeated local time when clocks change. A missing hour needs a different time.
- Compare a priority summary with the advanced timeline without rescanning. The table exposes interval bounds and coverage. Search and selection survive a round trip through incident details.
- Review the executable, module, exception, source limits and proposed next check together. A breakpoint alone cannot identify the responsible component. A Kernel-Power 41 event alone cannot establish a power supply failure.
- Review installed Windows software, services and startup entries with their sources. Inspect folder usage separately and preview the application's own temporary files.
- Import JSON schema 2, supported legacy reports, ZIP bundles, supported Apple crash reports and systemd crash journal JSON Lines. Windows also reads WER and EVTX. The app applies the installed rules again. An imported file can only establish partial coverage, even when its original collector had a longer interval.
- The interface is available in English, Italian, Spanish, French, German, Portuguese, Russian and Polish. The reduced motion option supplements supported system settings.

## Upgrade without losing a working profile

1. Close all instances. If you enabled Windows crash capture, retain the original profile and its action journal. Restore the original policy through the version that changed it before retiring that profile.
2. Keep the previous application folder. Make a private copy of the complete [profile](PRIVACY.md), including companion files. Use a separate directory for the new binaries. Start with a new profile or point `FAULTWITNESS_DATA_DIRECTORY` at a disposable copy.
3. Opening the history store migrates older supported SQLite layouts to schema 4 in a transaction. The new fields distinguish save time and repeated imports. Older entries without a recorded save time use the migration fallback. Retention uses save time. Check history dates and retention before using the profile for day-to-day work.
4. To roll back, close the application. Keep its profile separate and reopen the previous application with its original, untouched profile. If necessary restore the whole pre-upgrade backup into a fresh private directory. Avoid mixing a database from one backup with the journal files from another.

Rule database 1.0.0 separates the current correlation policy from earlier history. Repeated imports do not add local occurrences. A failed operation or a recovery warning in the capture journal needs review before further changes. Undoing a maintenance rename requires the matching file and journal. Early experimental maintenance journals lack this proof and are rejected.

## Evaluation limits

Use the [platform matrix](PLATFORMS.md) before selecting an archive. Hardware coverage varies by driver, operating system, access and record retention. Other users' logs, disabled sources and missing timestamps can leave gaps. No automatic symbol retrieval, kernel debugging or stack analysis is provided. Actions on Windows require an explicit local target. A report from another computer does not authorize actions on this one.

The app does not download updates. Use a separately verified full package for each update. Publisher signing, field validation across operating systems, performance across displays and testing with assistive technology remain open.

## Following a problem

Use **Follow this problem** from a local application crash or hang. Starting an investigation saves a small case in this profile if history is enabled. Choose one scenario and repeat the same activity. Record the trial result and review the local records for that time period. Log a change at the time you make it. Open **History** to continue. Only one case is active at a time.

A short run, an unavailable source, a different failure and a confirmed recurrence have different meanings. A lack of comparable failures so far is provisional. The timer never starts an application or performs a repair. In observation mode open a new instance yourself. If a launch was missed, use the guided timer. Stop before leaving the page if you intend to discard a draft. Leaving cancels observation.

### Updating and returning to an earlier preview

Keep the previous archive, quit the application and back up the entire closed profile, including SQLite companion files. Extract each release into a separate directory. For a trial upgrade set `FAULTWITNESS_DATA_DIRECTORY` to an absolute, private copy of that profile. Check counts, settings, case and permissions. Never point two running versions at the same profile. To roll back, close the application, restore the original profile copy and use the matching previous archive. This build reads investigation formats 1 and 2 and saves format 2. A warning without usable timing in an older case cannot establish precedence. Keep the original format 1 copy for preview 5. End the case in its matching version before retiring a profile if it should be deleted. No automatic update, elevation or migration of unrelated applications is needed.
