# Ripresa FaultWitness Next — validazione beta.4

Partire dal commit `42ebd4d` sul ramo di sviluppo locale, dopo `2cbcab2`. La Tappa 3 aggiunge **Analisi locale del dump** al dettaglio degli incidenti compatibili.

## Contratto della Tappa 3

- La scansione conserva i riferimenti ai file trovati nei percorsi locali già supportati e aggiunge `MEMORY.DMP`. Il lettore riconosce dal contenuto `MDMP` e le firme kernel `PAGEDUMP` e `PAGEDU64`. Per i dump kernel, LiveKernelReports indica la provenienza usata per l’etichetta. L’estrazione dei metadati supporta i minidump applicativi. I dump kernel ricevono una classificazione e uno stato esplicito.
- La conferma richiede orario del dump entro 30 secondi da un record attendibile, PID, istanza del processo e riscontro dell’eseguibile. I dati disponibili su versione, eccezione, modulo e offset possono escludere l’associazione. Un file condiviso fra incidenti della stessa scansione resta un candidato. La data di scrittura del file serve alla scoperta e viene esclusa dalla conferma.
- Il lettore gestito apre il file in sola lettura, con controlli su percorso locale e reparse point. Limita i minidump a 1 GiB, 512 stream, 1.024 moduli e 4 KiB per nome, con timeout cooperativo di 8 secondi. Legge soltanto intervalli necessari alla proiezione. La verifica della completezza delle pagine, la ricostruzione dello stack e i simboli sono fuori perimetro.
- I risultati restano nel risultato della scansione in memoria. Markdown e HTML includono i metadati approvati dei soli dump confermati. Nomi dei moduli ricavati dal dump, percorsi, indirizzi assoluti e contesto restano fuori da questa sezione di export. Il JSON usa il contratto precedente.
- `IDumpInspector` è il punto d’integrazione per un futuro debugger opzionale. Prevedere un processo separato, un risultato limitato e uno stato verificabile dei simboli prima di esporre dati dello stack. Il confronto indipendente di questa tappa usa DbgHelp solo nei test, su un fixture sintetico. [Documentazione Microsoft di MiniDumpReadDumpStream](https://learn.microsoft.com/windows/win32/api/minidumpapiset/nf-minidumpapiset-minidumpreaddumpstream)

## Verifiche eseguite

SDK .NET 10.0.404. Suite eseguite in sequenza con `dotnet test --no-restore -m:1`.

| Suite | Esito |
| --- | --- |
| Core | 29/29 |
| Rules | 293/293 |
| Windows | 191/191 |
| Export | 14/14 |
| UI mirata | 100/100 |

Il filtro UI comprende `DumpDetailTests`, `IncidentDetailAxamlTests`, `IncidentExplainabilityTests` e `Localization`. `DumpDetailTests` salva il dettaglio renderizzato con dati sintetici quando `FAULTWITNESS_DUMP_SCREENSHOT` indica un file PNG. `MinidumpInspectionTests` confronta il codice e l’indirizzo dell’eccezione e il numero di moduli con il lettore Windows. Verifica anche i limiti sui file grandi, gli errori di accesso simulati e l’annullamento.

## Validazione del candidato beta.4

1. Eseguire la pipeline di release validation e le suite complete sul candidato, incluso il pacchetto Windows self-contained e le regressioni di ricerca guidata, import, report e Capture.
2. In Windows isolato, verificare minidump raccolti da applicazioni di test su x64 e WOW64. Controllare processo, orario, associazione WER, modulo, offset e resa del caso con più artefatti. Le prove di questa tappa usano fixture sintetiche.
3. Verificare lettura annullata, percorsi con accesso negato, due candidati per la stessa app, tastiera, Narrator, finestre compatte, temi e testi nelle otto lingue.

## Stato cumulativo beta.4 — 16 novembre 2026 (residui bloccati dal controllo CLI)

- Stato iniziale pulito con `HEAD=42ebd4d`; `origin/main=d57d0a4`. Baseline e checkpoint delle tappe 1–3 confermati.
- Versione candidata impostata a `0.9.0-beta.4`; README, changelog, release notes inglesi preparati. L'asserzione di identità Core è stata aggiornata dopo il failure dimostrato sul valore beta.3.
- SDK selezionato: 10.0.404; runtime desktop di host 10.0.15. La pagina .NET ufficiale consultata il 16 novembre 2026 indica 10.0.15, rilasciato il 10 novembre 2026, come patch LTS corrente.
- Build Release completa: passata, 0 avvisi e 0 errori.
- Suite complete Release, eseguite in sequenza: Core 29/29, Design 27/27, Export 14/14, Rules 293/293, Windows 191/191, UI 580/580; totale 1.134/1.134.
- Rendering UI: catture Light/Dark per schermate principali, fixture di dettaglio crash e dettaglio dump sintetico; matrice esistente verifica otto lingue, disclosure/focus, larghezze compatte e scala DPI 1.5x/2x.
- Dopo la reinstallazione di Windows Sandbox, un quarto avvio minimo con `.wsb` a rete disabilitata è terminato subito con `0x8007041d` (exit `-2147023843`); l'eseguibile è presente, ma non è rimasto un guest utilizzabile. La reinstallazione non ha risolto l'avvio. Durante la validazione non ho abilitato componenti, servizi o Hyper-V né modificato la configurazione host.
- Bloccati in attesa di un ambiente Sandbox funzionante: dump reali x64/WOW64 e confronto indipendente; associazione WER osservata; reparse point e sostituzione file durante lettura; smoke test pulito del pacchetto. Non presentare tali prove come superate.
- Publish self-contained `win-x64` completato con runtime 10.0.15. Audit payload: 446 file, 196.840.097 byte, versione `0.9.0-beta.4+6ea965acf93c8a8aac513cb3e2b8ba3e0f3de2f5`; nessun errore.
- Audit archivio e manifest: passati. ZIP locale: `FaultWitness-0.9.0-beta.4-win-x64.zip`; dimensione 88.191.541 byte; SHA-256 `7b5fa9f485ceec77733baa4cce678a3a4014ce902ee87c31893e15e07bac891d`. SHA256.txt e hash ricalcolato coincidono; manifest: 465 file, RID `win-x64`, runtime 10.0.15.
- Dopo i quattro fallimenti del precedente metodo `.wsb`, dump reali x64/WOW64, associazione WER, confronto indipendente, reparse point/sostituzione file durante lettura e smoke test pulito restavano non verificati. Il candidato restava non pubblicabile.
- Conferma manuale Narrator ancora necessaria: aprire un incidente da tastiera e verificare gli annunci di riepilogo, fatti osservati, interpretazioni e prossimo controllo; espandere/chiudere righe tecniche e fonti verificando focus visibile e stato annunciato; in dettaglio dump verificare annunci per analisi, annullamento, completamento ed errore, inclusi i limiti dichiarati. Nessun push, merge o release.

### Follow-up Windows Sandbox CLI

- `wsb --version` restituisce `0.8.114.0`. L'help conferma `wsb start --config <XML>`, `wsb share --id <GUID> --host-path <percorso> --sandbox-path <percorso>` e `wsb connect --id <GUID>`; `share --help` indica `--allow-write` predefinito a `False`, quindi va omesso per i mount in sola lettura.
- Il desktop Sandbox già attivo è visibile nell'interfaccia. Dal contesto di esecuzione disponibile, però, `wsb list` va in timeout contattando `localhost:80`; un `wsb start` con ID GUID univoco è stato cancellato senza restituire l'ID. Non ho potuto enumerare la sessione, creare mount read-only o confermare un nuovo guest. Non ho usato file `.wsb` né modificato configurazioni host.
- Per la prossima esecuzione, usare: `wsb list`; `wsb start --config '<Configuration><Networking>Disable</Networking><VGpu>Disable</VGpu><ClipboardRedirection>Disable</ClipboardRedirection></Configuration>'`; `wsb list`; `wsb share --id <GUID> --host-path '<cartella pacchetto/fixture approvata>' --sandbox-path 'C:\FaultWitnessInput'` senza `--allow-write`; `wsb connect --id <GUID>`.
- Nessun controllo residuo della beta.4 è stato completato in questo tentativo. Il pacchetto non cambia e il candidato resta non pubblicabile.
