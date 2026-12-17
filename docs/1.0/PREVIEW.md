## FaultWitness 1.0 Preview 1

Find out what was recorded when an app closed, compare separate crashes and check whether the problem returns after a change. Everything runs locally, without an account or telemetry.

### Choose a download

| Desktop | Intel or AMD 64-bit | ARM64 |
| --- | --- | --- |
| Windows 11 | [Windows x64](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-win-x64.zip) | [Windows Arm](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-win-arm64.zip) |
| Linux with X11 or XWayland | [Linux x64](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-linux-x64.tar.gz) | [Linux ARM64](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-linux-arm64.tar.gz) |
| macOS | [Intel Mac](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-osx-x64.tar.gz) | [Apple silicon](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-osx-arm64.tar.gz) |

Each package includes its .NET runtime. The five additional builds are experimental. A hosted desktop test cannot establish compatibility with every display, local security policy or diagnostic source. Linux reads accessible systemd crash records. macOS reads supported crash reports. Windows offers additional event sources, OS change history and reversible settings maintenance.

**No publisher signature.** The macOS bundles have no Developer ID signature or notarization. Windows or macOS may block startup. Keep operating system protections enabled. If a security warning blocks launch, stop.

### Try it in two minutes

1. Download your package and [SHA256SUMS-all](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/SHA256SUMS-all). Compare the file’s hash with its line in that list. Use `Get-FileHash <file> -Algorithm SHA256` in PowerShell, `sha256sum <file>` on Linux or `shasum -a 256 <file>` on macOS. A match verifies file contents. It cannot establish the publisher’s identity. The original `SHA256SUMS` covers the Windows x64 ZIP and the examples.
2. Extract the entire archive to a new folder. Use a standard account. Start **FaultWitness.exe** on Windows, run `./FaultWitness` from the extracted directory on Linux or open **FaultWitness.app** in Finder on macOS. On Unix use `tar -xzf <file>` to retain execution permissions.
3. To explore without a system scan, download the [examples](https://github.com/ToroFede/FaultWitness/releases/download/v1.0.0-public-preview.1/FaultWitness-1.0.0-public-preview.1-examples.zip), verify the hash and extract them separately. Use **Ctrl+O** or **⌘O** to open **01-renderbench.json**. Compare the crashes. Then try **02-callback.json** to see how the conclusion changes when the codes differ.

A recurring pattern can narrow the investigation. It cannot prove the cause. Short trials, incomplete sources and missing log checks can leave the result open. The default summary omits names, exact times and change history. For private reanalysis, explicitly select a detailed JSON or ZIP. Review anything you share.

### Feedback

[Report a problem with an example](https://github.com/ToroFede/FaultWitness/issues/new?title=%5BPreview%201%5D%20Problem%20with%20an%20example&body=This%20issue%20is%20public.%20Describe%20an%20invented%20example.%20Leave%20out%20personal%20records%2C%20logs%2C%20reports%2C%20screenshots%20and%20file%20paths.%0A%0AExample%20file%20and%20app%20language%0A%0ASteps%20to%20reproduce%0A1.%20%0A2.%20%0A%0AWhat%20I%20expected%0A%0AWhat%20I%20saw%0A%0ACan%20I%20reproduce%20it%3F) · [Describe an unclear step](https://github.com/ToroFede/FaultWitness/issues/new?title=%5BPreview%201%5D%20Unclear%20step&body=This%20issue%20is%20public.%20Describe%20an%20invented%20example.%20Leave%20out%20personal%20records%2C%20logs%2C%20reports%2C%20screenshots%20and%20file%20paths.%0A%0AMy%20goal%0A%0AScreen%20or%20command%0A%0AWhere%20I%20got%20stuck%0A%0AWhat%20I%20expected%20to%20see%20next) · [Report a vulnerability privately](https://github.com/ToroFede/FaultWitness/security/advisories/new)

Issues are public. Use the invented examples. Keep diagnostic reports, logs, screenshots containing personal information and dumps private.

[Quick start](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/README.md) · [Privacy](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/PRIVACY.md) · [Upgrade and rollback](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/RELEASE.md) · [Validation scope](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/VALIDATION.md)

### In italiano

FaultWitness aiuta a ricostruire un arresto, confrontare gli episodi e controllare se il problema ricompare dopo una modifica. Funziona in locale, senza account e senza telemetria.

Scegli il sistema e il processore nella tabella. Verifica l’impronta in **SHA256SUMS-all** e decomprimi l’intero archivio. Apri **FaultWitness.exe** su Windows, **FaultWitness.app** sul Mac o esegui `./FaultWitness` su Linux. Mantieni attive le protezioni di sistema. Le build sono prive di firma dell’editore. macOS può bloccare l’apertura. Windows ARM64, Linux e macOS sono sperimentali.

Per provare l’app senza analizzare il tuo computer, estrai gli esempi a parte e apri un file JSON con **Ctrl+O** o **⌘O**. Puoi rispondere in italiano nei moduli di feedback. Le segnalazioni sono pubbliche. Usa i casi di esempio e tieni privati rapporti, registri e schermate personali.
