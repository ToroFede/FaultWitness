# FaultWitness 0.9.0-beta.4

FaultWitness 0.9.0-beta.4 is a Windows x64 pre-release for evidence-first review of supported stability records.

## Highlights

- Guided incident search can use a symptom and an optional application. Incident correlation considers Windows Event Log, Windows Error Reporting and Reliability evidence while preserving separate nearby crashes and leaving ambiguous dump files as candidates.
- Incident details show recorded application and executable, faulting module, exception code and its limited interpretation, available versions and offsets, source provenance, collection coverage, confirmed facts, interpretations, diagnostic limits and a relevant next check.
- Eligible application minidumps can be inspected locally on demand. The bounded reader reports metadata available in the file and correlates a dump only when the required process identity and timing evidence agree.
- Markdown and HTML include approved metadata from confirmed dumps. JSON retains its existing contract. Raw dump contents, module paths and memory are not added to exports or support bundles.
- Default Markdown and HTML privacy redaction preserves recognized application and module version fields while continuing to redact IP literals in other report content.
- Existing import/export and Capture/Restore workflows remain available with their established privacy, confirmation and recovery safeguards.
- The interface uses labeled status indicators and expandable technical and provenance rows, with the existing eight languages and keyboard-accessible disclosures.

## Compatibility and limitations

- Supported desktop target: Windows 11 on x64 Intel/AMD PCs. Windows ARM64, Linux and macOS are not supported releases.
- The package is self-contained and carries .NET 10 LTS runtime 10.0.15.
- FaultWitness reports supported evidence; it does not establish root cause beyond what the records support. Incomplete collection or missing data is stated explicitly.
- Minidump inspection is limited to metadata. Stack analysis, symbol resolution and in-depth memory inspection are not supported. Kernel dumps are classified but are not parsed as application minidumps.
- The package is unsigned. Windows may show Unknown publisher or SmartScreen warnings. SHA-256 verifies package integrity, not publisher identity.
- A complete support bundle may exceed the bounded import limits; selected-incident exports remain available.

See the [beta.4 validation report](release-validation-0.9.0-beta.4.md) for the verified candidate's test and package results.
