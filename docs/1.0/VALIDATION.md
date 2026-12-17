# Public preview validation

On a clean Windows x64 checkout, run `pwsh -NoProfile -File scripts/validation/Test-LocalPreview.ps1 -Run preflight` with the .NET 10 SDK. The script restores the locked dependencies, checks the vulnerability audit, builds in Release and runs Core, Design, Rules, Export, Windows and UI tests. It excludes live collection, live UX tests and the local event log export. The UI tests use Skia in a headless window. They cannot establish monitor frame rates or screen reader compatibility.

Run `pwsh -NoProfile -File scripts/Build-PublicPreview.ps1` with the Windows build tools and Python 3.12 or later. Each run needs a fresh output directory. The package check extracts both archives, checks file hashes and version metadata, rejects the elevated helper and tests two invented reports with both Windows entry points. It checks summary redaction and refusal to overwrite a file. See [diagnostic cases](CONTROL-CASES.md) and [the preview workflow](../../.github/workflows/preview.yml).

The tests cover controlled scenarios. Field accuracy, broader accessibility checks, signing and native release tests on other platforms remain open. The notes below record earlier internal builds. Their timings and test counts belong to those builds.

## Internal 1.0 validation protocol

Use the [control cases](CONTROL-CASES.md) for diagnostic decisions. Compare against source revision `305a6bc`. The delivery includes individual test results, a native client-area recording, measured Windows runs with both build orders, simulated interactions and extracted-package checks. Separate keyboard directions and exclude stationary commands when reporting movement. Only the matching private validation record describes the results of this build.

The native interaction harness uses a real Avalonia window, in-memory services and synthetic failures. Interaction logs record commands dispatched at the requested coordinates. These checks do not establish field accuracy, physical display delivery times or usability with people.

# Preview 6 verification

The [control cases](CONTROL-CASES.md) define the expected decisions before validation. The private delivery includes the measured results in `final6/VALIDATION.md`, the test inventory, paired desktop samples and package checks. The measurements below belong to the previous build.

# FaultWitness 1.0.0-preview.5 verification

17 December 2026. Release inputs **2efad5ed152a86995f1fa855c7808b97d7067bcb** on the local release branch. The starting desktop was preview 4 from eef796a, followed by the validation checkpoint 517ec26. The working tree was clean before restore and after the test run. Any subsequent handover commit changes documentation only.

## Build and test results

Windows x64, SDK 10.0.405. Locked restore, solution build with analyzers and no warnings or errors. The NuGet advisory query covered transitive dependencies in 17 projects and returned no affected package at query time. This is a point-in-time dependency check.

| Project | Selected | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Core | 43 | 43 | 0 | 0 |
| Design | 27 | 27 | 0 | 0 |
| Rules | 348 | 348 | 0 | 0 |
| Export | 40 | 40 | 0 | 0 |
| Windows | 224 | 224 | 0 | 0 |
| UI | 721 | 721 | 0 | 0 |
| **Total** | 1403 | 1403 | 0 | 0 |

The 53 cases added since preview 4 cover Core (14), Rules (6), Export (11) and UI (22). Design and Windows counts are unchanged. The UI checks for large exports now await the background preview before checking content and keyboard order. They also check the disabled state during preparation, cancellation and format changes.

Three live cases were excluded by name before running each test host. The filters are Evtx_EmptyExportWithImpossibleRecordId_IsReadable, LiveUxValidationTests and WhatChangedLiveValidationTests. No host log export, personal incident scan or live change inventory was authorized. The remaining suites ran sequentially in Release. The private evidence includes a test-level list, per-project totals and the commit. The original TRX files remain local because they can contain workstation paths.

An earlier candidate lost a provider string when another record shared its ID in the HTML test. The filter now checks the source, channel, provider, event ID and time. Four image checks needed the capture folder created before use. Those cases and the original encoding check passed on the final revision. One more assertion checks that the essential overview, Health and detail surface the same stop code and the same prioritized check.

## Interpretation and follow-up

The deterministic episode policy is version 1.0. The stored analysis rule database remains 1.0.0. Fresh summaries retain the conclusion identifier and policy version for the twenty newest incidents displayed. Earlier compact rows remain readable. Changing a comparison in the detail temporarily selects a different question. An individual support summary keeps the scoped conclusion and omits the other record. A full export uses the default comparison for each episode.

Synthetic checks cover an earlier build, a changed exception, duplicate and unrelated records, a conflicting confirmed dump, incompatible binary offsets, a derived report, an ambiguous local time, independent graphics episodes and a pre-symptom memory warning. The controlled trial tests distinguish an unobserved launch, a five-minute trial, adequate exposure, an unrelated error, a repeated signature and multiple simultaneous changes. Homogeneous module observations are test inputs. A dump-only module cannot supply a successful-session measurement. No accuracy percentage on real incidents follows from these checks.

## Windows desktop and migration

The extracted desktop and launcher completed four synthetic review operations as a standard user. Their elapsed times in ms were 7414, 2297, 2400, 3119. These include startup, parsing, navigation, writing the summary and shutdown. An imported file with Linux and macOS sample events produced both applications. An attempt to overwrite the summary returned 8 without changing its digest.

A new isolated preview 4 profile was created with the earlier package. Preview 5 opened a copy, preserved settings, incident IDs and the import fingerprint, and added a distinct report. The resulting copy contained two scans and five incidents. SQLite integrity was checked. The untouched original retained its original hashes. A separate disposable copy went from two scans to zero after clear and to one scan and two incidents after reimport. A production downgrade, real acquisition and clean-machine installations remain untested.

## Responsiveness

Headless Skia, 1,280 × 800 DIP, 800 synthetic incidents, reduced motion. Four new test processes per build, 24 jumps each. Stopwatch spans list layout, dispatcher processing and a forced render. The earlier series is archived in perfVerified. The new series is in perf5. Percentiles use nearest rank. Selection, cancellation and working set each have only four values.

| Metric | Preview 4 | Preview 5 |
| --- | ---: | ---: |
| Scroll median, ms | 13.54 | 13.26 |
| Scroll p95, ms | 24.37 | 25.56 |
| Scroll max, ms | 30.48 | 37.67 |
| Within 1/60 s | 83 / 96 | 87 / 96 |
| Select median, ms | 74.58 | 78.69 |
| Cancel median, ms | 11.50 | 11.02 |
| Working set median, MiB | 149.18 | 144.68 |

Preparing an empty view when the list is idle moves construction away from the first click. Deferring technical disclosures avoids building their contents before they are opened. Actual case evaluation remains tied to the selected incident. The early integrated run measured 79.81 ms for selection. Render costs also vary with startup, cache state and scheduling. Cancellation still includes the feedback change and a render. A working set includes native graphics and runtime allocations. These samples cannot establish a leak or a single cause.

Native Win32, 1,280 × 800 DIP, scale 1.5, nominal 165 Hz, active animations. Four alternating pairs of fresh processes, with the original 517ec26 source as the control. The harness used the real window with synthetic services. It awaited a rendered compositor batch after each animation callback. A jump includes the active large change. There are four select, back and cancel cycles per process. All 16 returns restored focus in each build.

| Action | Samples per build | Median 4, ms | Median 5, ms | p95 4, ms | p95 5, ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Jump | 96 | 23.50 | 23.75 | 26.22 | 30.86 |
| Select | 16 | 47.96 | 48.29 | 204.00 | 197.52 |
| Back | 16 | 26.25 | 29.98 | 84.60 | 70.01 |
| Cancel | 16 | 17.87 | 18.32 | 19.48 | 20.43 |

Active jumps within 16.7 ms went from 4 to 4 out of 96. Final resident medians were 229.84 and 232.48 MiB. Completion of a rendered batch does not measure monitor presentation. Neither test establishes a steady 60 or 165 frames per second.

A separate synthetic Windows executable was the only target of the named-process test. Idle and waiting measured 0 and 15.625 ms of CPU over about six seconds apiece, with 7736 and 18344 managed bytes allocated. The helper returned exit codes 0 and 7 in separate runs. Cancellation left the helper running to its scheduled end. These single runs include harness overhead. They do not measure long-term power consumption.

## Visual evidence

The offline gallery has 118 original image files and 9 sliding comparisons from the two builds. Its controls were checked with JavaScript and all PNG references were validated. The measured overlay error was 0.0 DIP across 8 intervals. The H.264 example plays the recorded time differences between adjacent Skia captures with holds between actions. The 50.63 second file has been decoded. Repeated video frames do not represent additional application frames.

## Distribution checks

The six payloads carry the same revision. 142 application assemblies have the expected product and file versions. Verification covers archive layout, SHA-256, extracted payloads, descriptions, architecture, inventories, license records and CycloneDX metadata. Counts exclude the internal manifest.

| Target | Files | Third-party entries | Archive SHA-256 |
| --- | ---: | ---: | --- |
| win-x64 | 475 | 28 | `92eac0aaffe91a714617ec7ab1e3ba516774976f387e83a34ee1eaa8f2cdb64a` |
| win-arm64 | 474 | 28 | `0a83347e08d50b72e447f74d612de9c5404ed8e19b26b89ca642b24249d91643` |
| linux-x64 | 266 | 24 | `7f6f8b54245eacd5b9f836302eeb1a575bb66ea3acc34f62d0d9ce9019ccf0d4` |
| linux-arm64 | 266 | 24 | `540f586ecfe3d9aa437735e81639349c47497bee53839783b5ea278e05b7ea26` |
| osx-x64 | 267 | 24 | `cdf80e65b1bffa4ea2381669f520c5d320b60a11eae8a8b2f2f6b6fc515469d1` |
| osx-arm64 | 267 | 24 | `275fb8fdbc3c939946ef2ee1a568f26db5fbc01c41bbc4ad6c114495c395fc6b` |

The packages are unsigned evaluation builds. Only Windows x64 ran natively. Release gates remain for clean host tests, assistive technology, live diagnostic accuracy, privileged capture and recovery in a dedicated environment, native Linux and macOS testing, ARM64 machines, publication responsibilities, signing and macOS notarization. See PLATFORMS.md, PRIVACY.md, RELEASE.md and REGULATORY.md for the decision boundaries.
