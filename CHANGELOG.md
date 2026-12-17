# Changelog

## 1.0 Preview 1 · Windows 11 x64

- Copy a minimal support summary by default. Choose a detailed report for private reanalysis.
- Separate recurring groups from comparisons of individual crashes and explain Windows callback exceptions.
- Keep short controls out of the display-warning comparison. Mark saved trials awaiting a log check.
- Ship a portable Windows x64 build without privileged capture and a separate set of synthetic examples.

## 1.0.0 · Internal build

- Start from one app failure and track recurrences even if the change is already in place. Check records for a selected trial with explicit consent.
- Keep failures at a change boundary in one period. Compare the exposure and total length of a trial with the same reference session. Mark a display warning between two different failures as ambiguous.
- Separate imported computer identities and preserve valid error-report links through a redacted export. Distinguish identical displays by primary role and desktop coordinates when available.
- Inspect missing sources from an empty result. Find tools using common symptoms and component names.

## 1.0.0-preview.7

Guided results, technical filters and a device-by-device inventory. Home offers a shortcut to resume a check. Unverified launches stay out of the measured sample.

## 1.0.0-preview.6

Check which trials count, compare the timing of display warnings across sessions and see why a comparison changes the next step. Review the effect on the saved investigation before turning off retention. Open the restart timeline directly from the incident.

## 1.0.0-preview.5

Compare episodes, follow one local problem across trials and check whether it returns after a change. The charts now label priority dates and support summaries distinguish comparison scope. See the [release notes](docs/1.0/RELEASE.md) for diagnostic scope, data handling and remaining platform checks.

## 1.0.0-preview.4

- Used the same review priority and color in the report, incident list and detail.
- Made compatible crashes with separate signatures reachable from an imported overview even when no event needs priority review.

## 1.0.0-preview.3

- Added an inline comparison of two Windows crashes with separate states for matches, differences and unavailable values.
- Made interval lengths and incident totals explicit on both charts. Moved timestamps and priority alongside the incident on wider layouts.
- Summarized available hardware and application counts in System and made diagnostic sources discoverable on demand.

## 1.0.0-preview.2

- Reworked dashboard totals, active filters, priority guidance and settings in both themes.
- Preserved the selected incidents and exact time bounds while searching. Priority shortcuts now refer to the displayed analysis.
- Connected timeline selection, detail and keyboard return with interruptible motion. Reduced layout work when scrolling large lists.
- Extended read-only CPU, memory and firmware inventory on Linux and macOS. Added a category breakdown to the profile preview.

## 1.0.0-preview.1

- Added the desktop investigation flow, source-aware timelines, report review and reversible profile maintenance.
- Added native providers for Linux and macOS and extended Windows inventory and crash correlation.
- Updated the shared report reader, storage migration, redaction and self-contained packaging.
- See the [release and upgrade guide](docs/1.0/RELEASE.md) for compatibility limits.

## 0.9.0-beta.4

- Added guided incident search by symptom and optional application, with more explicit correlation and deduplication across Windows event records, Windows Error Reporting and Reliability data.
- Added local, on-demand application minidump metadata inspection for eligible incidents. Ambiguous artifacts remain candidates and are not treated as confirmed evidence.
- Expanded incident details and Markdown/HTML summaries with observed application, module, exception, available versions and offsets, source provenance, diagnostic coverage, limitations and a relevant next check.
- Fixed privacy-redacted Markdown/HTML summaries so recognized application and module versions remain visible while IP literals elsewhere stay redacted.
- Preserved the existing JSON export contract and default export redaction; raw dump contents are not included in reports or support bundles.
- Kept Capture and Restore workflows and their existing confirmation, journal, rollback and recovery safeguards.
- Clarified that stack analysis, symbol resolution and in-depth memory inspection are not supported.
