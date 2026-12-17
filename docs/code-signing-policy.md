# Code signing policy

FaultWitness 1.0 Preview 1 is distributed without a publisher signature on all platforms. The elevated helper is absent. macOS notarization has not been performed. No signing identity, provider or integration is assumed.

## Desktop release checklist

- Windows. Sign the approved launcher, apphost and first-party binaries before final packaging. Use SHA-256 file and timestamp digests with an approved RFC 3161 service. Verify each signature and trust chain with [SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool).
- macOS. On an authorized Mac, review native libraries, entitlements and the hardened runtime. Sign nested code before the outer bundle using the distributor's approved identity. Follow [Apple's notarization procedure](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution), staple the ticket where applicable and verify Gatekeeper assessment on a clean machine.
- Linux. Agree on a distribution channel and trusted key before producing repository metadata or detached signatures. Verify the resulting archive on a separate host.
- For every target, compute the manifest and external checksums from the final bytes after all signing operations, then repeat extraction and startup tests. Keep normal platform protections enabled.

## Unsigned preview

The Windows binaries in FaultWitness 1.0 Preview 1 are distributed without a trusted Windows code-signing certificate. Windows may therefore show “Unknown publisher” and/or a Microsoft Defender SmartScreen warning. This does not mean Windows has cryptographically verified the publisher. The release provides a SHA-256 checksum for verifying the package bytes. A matching checksum cannot verify the publisher's identity. Users should keep normal Windows security protections enabled.

## Scope

Trusted Authenticode signing is intended for first-party Windows release executables produced by the official GitHub Actions release workflow:

- FaultWitness.exe
- app/FaultWitness.exe

Third-party binaries, including the self-contained .NET runtime and NuGet dependencies, are not in the planned project-certificate scope. Managed assemblies and resource assemblies are also outside the initial scope unless this policy is reviewed before a future signing configuration is approved.

## Team roles

The project is maintained by Federico Santoro (GitHub: [@ToroFede](https://github.com/ToroFede)), the repository owner.

- **Author / committer:** Federico Santoro.
- **Reviewer:** Changes are reviewed before entering a signed release branch or tag; contributions from other people are reviewed before merge.
- **Signing approver:** The repository owner approves each future release signing request.

All project members with repository or signing-provider access must use multi-factor authentication. A signing request is never approved solely because a build succeeds.

## Release provenance and approval

Only a clean, reproducible Windows x64 build from the public [ToroFede/FaultWitness](https://github.com/ToroFede/FaultWitness) repository may be submitted for signing. The official release workflow must run on GitHub-hosted runners, record the source commit, audit the unsigned payload, and provide provenance to the selected trusted signing provider for origin verification. A maintainer manually approves each signing request after confirming the intended source revision, release scope, and artifact configuration.

For future releases that use this policy, signed production artifacts are limited to supported public releases and public beta/pre-release candidates from an explicitly approved source commit. The immutable release tag is created only after signing and final validation, and must identify that same commit. Pull-request, development, local, and unreviewed builds must not receive production signatures; a workflow re-run requires a fresh manual review and approval. Preview 1 is covered by the unsigned preview notice above.

When trusted signing is implemented, release materials will identify the actual signing provider and certificate accurately. No provider or certificate attribution is claimed before signing is active.

## Key protection, timestamping, and verification

No exportable private signing key is stored in this repository, on a developer workstation, or in GitHub. If a managed signing service is used, its protected key storage retains the private key. The release workflow uses only the least-privilege credential needed to submit an approved signing request.

Future signatures must use SHA-256 Authenticode signing and a trusted RFC 3161 timestamp. Before packaging a signed release, the workflow verifies the signer, certificate chain, timestamp, and signature validity using Windows Authenticode rules. For every release, including unsigned evaluation builds, the package manifest and SHA-256 checksum cover the published bytes. A checksum verifies package integrity against the published checksum; it does not authenticate the publisher.

## Integrity, incidents, and revocation

If a signing credential, signing workflow, signed artifact, or release provenance is suspected to be compromised, the maintainer will pause signing and publication, investigate, notify the signing provider as applicable, revoke or replace affected signatures/certificates where possible, and publish corrected release guidance.

## Privacy

Signing processes must not transfer project, contributor, or user information to another networked system except for information necessary to the explicitly approved signing operation. See the [README privacy section](../README.md#privacy-and-exports) for desktop data handling.
