# Security policy

## Reporting a vulnerability

A crash listed in FaultWitness is usually a problem in another program or a system event. Report a FaultWitness vulnerability when the application, its dependencies, the capture helper or its distribution could expose data, cross an access boundary or perform an unintended action.

Use [GitHub private vulnerability reporting](https://github.com/ToroFede/FaultWitness/security/advisories/new) to contact the FaultWitness maintainer, [@ToroFede](https://github.com/ToroFede). If you cannot open the private form, request a private contact in a public issue without describing the vulnerability. No response deadline is guaranteed.

Include the version from Settings, architecture, expected behavior, observed impact and the shortest reproduction you can provide with invented data. Keep personal logs, credentials, raw dumps, private reports and security-sensitive details out of public issues and discussions. Review any redacted example before sharing.

## Using the preview

- Keep the main window unelevated. Unpack each version separately in a directory you control. The Windows package is unsigned. A SHA-256 comparison checks bytes against a reference supplied separately. It cannot authenticate the publisher.
- Treat imports and dumps as untrusted. Supported data is parsed locally under format and size limits. ZIP entries are read in memory and limited to the expected names. Large bundles, split archives and ZIP64 indexes are outside the exchange format. Use a single-incident report if the full analysis is too large.
- The Windows preview omits the elevated helper. It cannot change Windows crash capture settings. For earlier builds, see the [recovery notes](docs/capture-next-crash-security.md).
- Keep crash dumps private. They may contain credentials, document text or memory from other applications. See [retention, exports and recovery](docs/1.0/PRIVACY.md) before sharing or clearing history.

## Updates and triage

FaultWitness 1.0 Preview 1 is an evaluation release for Windows 11 x64 with experimental Windows ARM64, macOS and Linux packages. No maintenance term is promised. There is no automatic updater. Use the complete verified package and preserve the previous profile until migration is checked.

For each report, record the affected archive digest, component and version from its inventory, exposure, affected platforms, time of discovery and containment options. Reproduce in isolation, check adjacent versions and architectures, document the fix and add a regression test. Review upstream advisories and the packaged runtime and native binaries as well as NuGet dependencies. Rebuild, verify, test the extracted application and refresh inventories and checksums. Coordinate disclosure privately and publish remediation guidance through the approved distribution channel.

The repository owner coordinates private triage. For active exploitation or a severe product security incident, assess notification duties immediately and record decisions and timings separately from ordinary application crashes.
