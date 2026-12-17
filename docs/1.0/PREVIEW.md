## FaultWitness 1.0 Preview 1

Find out what Windows recorded when an app closed, compare separate crashes and check whether the problem returns after a change. Everything runs locally, without an account or telemetry.

**Windows 11 x64 · Portable · Unsigned**
This preview includes its own runtime. Other platforms are experimental. Administrator access and changes to Windows crash capture settings are outside this preview.

### Try it in two minutes

1. Download **FaultWitness-1.0.0-public-preview.1-win-x64.zip** and **SHA256SUMS**. In the download folder, run `Get-FileHash .\FaultWitness-1.0.0-public-preview.1-win-x64.zip -Algorithm SHA256` in PowerShell. Compare the result with the matching line in SHA256SUMS. A matching hash confirms the file contents. It cannot establish the publisher’s identity.
2. Extract the whole ZIP into a new folder. Open **FaultWitness.exe** at the top level as a standard user. Keep Windows protections enabled. If the file is blocked or the checksum differs, stop.
3. To explore without a system scan, download **FaultWitness-1.0.0-public-preview.1-examples.zip**, verify its hash in the same way and extract it separately. Press **Ctrl+O** and open **01-renderbench.json**. Compare the two crashes. Then try **02-callback.json** to see how the conclusion changes when the codes differ.

A recurring pattern can narrow the investigation. It cannot prove the cause. Short trials, incomplete sources and missing log checks can leave the result open. The default summary omits names, exact times and change history. For private reanalysis, explicitly select a detailed JSON or ZIP. Review anything you share.

### Feedback

[Report a problem with an example](https://github.com/ToroFede/FaultWitness/issues/new?title=%5BPreview%201%5D%20Problem%20with%20an%20example&body=This%20issue%20is%20public.%20Describe%20an%20invented%20example.%20Leave%20out%20personal%20records%2C%20logs%2C%20reports%2C%20screenshots%20and%20file%20paths.%0A%0AExample%20file%20and%20app%20language%0A%0ASteps%20to%20reproduce%0A1.%20%0A2.%20%0A%0AWhat%20I%20expected%0A%0AWhat%20I%20saw%0A%0ACan%20I%20reproduce%20it%3F) · [Describe an unclear step](https://github.com/ToroFede/FaultWitness/issues/new?title=%5BPreview%201%5D%20Unclear%20step&body=This%20issue%20is%20public.%20Describe%20an%20invented%20example.%20Leave%20out%20personal%20records%2C%20logs%2C%20reports%2C%20screenshots%20and%20file%20paths.%0A%0AMy%20goal%0A%0AScreen%20or%20command%0A%0AWhere%20I%20got%20stuck%0A%0AWhat%20I%20expected%20to%20see%20next) · [Report a vulnerability privately](https://github.com/ToroFede/FaultWitness/security/advisories/new)

Issues are public. Use the invented examples. Keep diagnostic reports, logs, screenshots containing personal information and dumps private.

[Quick start](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/README.md) · [Privacy](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/PRIVACY.md) · [Upgrade and rollback](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/RELEASE.md) · [Validation scope](https://github.com/ToroFede/FaultWitness/blob/v1.0.0-public-preview.1/docs/1.0/VALIDATION.md)

### In italiano

FaultWitness aiuta a ricostruire un arresto, confrontare gli episodi e controllare se il problema ricompare dopo una modifica. Funziona in locale, senza account e senza telemetria.

Scarica il pacchetto **win-x64** per Windows 11 e controllane l’impronta come indicato sopra. Il programma è privo di firma digitale. Mantieni attive le protezioni di Windows. Estrai l’intero archivio in una cartella nuova e apri **FaultWitness.exe** come utente normale. Per provare l’app senza analizzare il tuo computer, estrai a parte gli esempi e apri un file JSON con **Ctrl+O**.

Puoi rispondere in italiano nei moduli di feedback. Le segnalazioni sono pubbliche. Usa i casi di esempio e tieni privati rapporti, registri e schermate personali.
