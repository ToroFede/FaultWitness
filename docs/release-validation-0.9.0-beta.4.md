# FaultWitness 0.9.0-beta.4 — validation report

Status: **LOCAL CANDIDATE — NOT CLEARED FOR PUBLICATION**.

## Candidate and automated checks

- Source commit d5ea0ca9dfa4ce562f14ed2a56f854e276774088. The candidate includes Tappa 1 (3607e98), Tappa 2 (2cbcab2) and Tappa 3 (42ebd4d) on beta.3 baseline d57d0a4. Tappa 4 has not started.
- Final x64 self-contained ZIP SHA-256: 3823484f92d0da65e1fe2b8f1aa1014fb81c371750a2babd33555d2e3a6fb932. Its SHA256.txt sidecar matches. The release artifact audit passed: 466 ZIP files, 465 manifest hashes; source revision and launcher ProductVersion match d5ea0ca9dfa4ce562f14ed2a56f854e276774088.
- The separately recorded checksum 961c9ef5442fda264ac7eafcbd1e50f0d36a2b962eee591404293b9b99a4ee3c was for an intermediate package in a different folder; it is not the final candidate checksum.
- Release publish of the candidate: zero warnings and errors. The package includes .NET 10.0.15.
- The complete Release suites passed before the export correction: 1,134 passed, zero failed. They were not repeated. After the correction, the targeted Export project passed 15/15 with zero warnings/errors.
- Automated coverage includes guided search/correlation, import/export, Capture/Restore, dump parser bounds and malformed layouts, cancellation, access errors, strict candidate handling, keyboard focus, accessible names, localization, themes, compact widths and render scaling.

## Real-PC run — 16 November 2026

The user-authorized app run used the existing beta.3 local application-data profile. It read existing evidence. No intentional crash, Windows configuration change, or deletion/edit of an original dump was performed; no data was uploaded.

The final package launched, scanned the last seven days in about 7.52 seconds, exported Markdown, HTML and JSON locally, and closed normally. The scan showed 2,263 items: 0 requiring attention, 7 notable and 2,256 contextual. The UI rendered in Italian and Dark theme.

Guided search found the existing FC27.exe crash on 12 November 2026 at 17:49:07. Local dump analysis showed exception 0x80000003 (breakpoint; cause not established), module FC27.exe, offset 0x160D11E, exception address 0x14160D11E, x64 process/system, PID 17296, process start 16:08:01, and 134 loaded modules. The dump time was 17:49:11; Application Error and Reliability were at 17:49:07, WER at 17:49:11. The application displayed a confirmed dump association and three source records. A memory stream existed but was not analyzed. The recommendation was to compare exception, module and offset across confirmed dumps if the failure recurs.

This is one coherent real sample, not an independent metadata comparison. Event Viewer/Get-WinEvent and Reliability data could not be independently read in this execution context. No real multi-dump, ambiguous-candidate, x64-versus-WOW64 comparison or side-by-side beta.3 run was completed.

### Exports and privacy

Incident-scoped exports were saved locally: Markdown 25,430 bytes, HTML 28,107 bytes, JSON 43,186 bytes. JSON parsed as one incident with three source records. Markdown and HTML retained the application/module version facts after the targeted redaction correction.

The saved exports contained no user-profile path, current account name, repository/user-data root, raw XML, dump bytes or raw-memory payload. Four-component numeric strings found by the scan corresponded to version fields, not IP addresses. Markdown and HTML contained no .dmp reference. Structured JSON retains AppPath, ModulePath and WER AttachedFiles/StorePath fields, including non-profile diagnostic paths and a dump-file reference; dump bytes are excluded. Review JSON metadata before sharing.

The export correction protects only recognized numeric application/module version facts in Markdown/HTML before normal redaction. The targeted regression tests passed. JSON behavior and field contract were not changed.

Two previous at-rest samples on this PC were about 292 MB and 0.1% CPU; these are not scan-time peaks for the final package. The measured scan duration and responsive UI do not replace a controlled resource benchmark.

## Still unverified

- Isolated Windows Sandbox validation with real x64 and WOW64 dumps and independent Windows metadata comparison.
- Multiple real dumps and closely spaced crashes, false-positive/false-negative association cases, reparse points, file replacement, denied access, cancellation and large-dump resource limits.
- Clean-environment package smoke test. The actual-PC launch/use/close smoke passed, but it was not an isolated clean profile.
- Narrator speech, keyboard/focus walkthrough, Light theme, DPI/compact windows and all eight runtime languages. Automated checks cover accessible names and keyboard basics but do not verify Narrator announcements. A manual procedure is in the local validation report.

## Verdict and scope

The final package is suitable for continued local inspection but **not yet publishable**. Complete the isolated real-dump/correlation and path-security tests, independent metadata comparison and human Narrator check before approval.

Minidump analysis currently reports bounded local metadata only. Stack analysis, symbol resolution and in-depth memory analysis are not supported. No push, merge or release was performed. Tappa 4 remains unstarted.
