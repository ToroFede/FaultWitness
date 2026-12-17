# Tappa 4C Final — checkpoint parziale Home

Stato: **Tappa 4 non completata**. Questo checkpoint ricostruisce la Home e due visualizzazioni condivise; non attesta la conformità visiva completa a Unified. Il riferimento e i rendering precedenti sono conservati. Baseline: `3e5cf75`.

## Risultato

- Home essenziale: riepilogo osservato, motivazione della priorità, gruppi diagnostici e pannello con prossimo controllo, copertura e ricerca. Le azioni secondarie rimangono disponibili.
- Home avanzata: conteggi separati di incidenti, gruppi e record; grafico, copertura, distribuzione delle gravità e gruppi sotto. I gruppi riutilizzano la proiezione della pagina Salute e aprono le occorrenze esistenti.
- Il grafico temporale è disegnato con primitive Avalonia; i controlli sovrapposti conservano selezione, tastiera, nomi accessibili, tooltip e tabella alternativa. Il colore delle barre rappresenta la **priorità massima** nel bucket, non la gravità. La distribuzione per gravità è separata e proporzionale ai conteggi effettivi.
- La rappresentazione della copertura usa gli intervalli effettivamente disponibili; gli intervalli ignoti non diventano copertura positiva. Gli otto bucket del periodo settimanale coincidono, quando possibile, con giorni locali, troncati ai limiti reali; il primo e l'ultimo possono essere parziali. Le celle hanno larghezza categoriale uguale, non rappresentano una scala continua proporzionale alle ore. Il dettaglio accessibile conserva gli estremi completi.
- Sono state aggiornate risorse nelle otto lingue e alcune diciture italiane. Nessuna modifica al motore diagnostico, ai collector, alle correlazioni, al parser, al database o all'export.

## Materiale visivo

`artifacts/stage4c-final/rendered/` contiene i rendering Avalonia effettivi e quattro confronti affiancati con Unified. La fixture è esclusivamente di test: tre incidenti, due gruppi e otto record sintetici, copertura completa, parziale e non disponibile. I dati della fixture e del prototipo hanno la stessa dimensione ma non sono identici in ogni dettaglio. Sono presenti anche finestra stretta, 800 incidenti sintetici, inglese, tedesco, assenza di analisi e assenza di incidenti. I rendering non sono una verifica manuale di Narrator o DPI fisici.

## Differenze e lavoro rimanente

La Home è più vicina alla struttura approvata ma restano differenze evidenti nella shell, nella tipografia, nei controlli, nelle righe dei gruppi e nella densità complessiva. La copertura è bucketizzata: non va interpretata come misura continua esatta. La fase non soddisfa ancora tutti i criteri di accettazione.

Restano da ricostruire e verificare rispetto ai prototipi: shell e navigazione; Salute con righe realmente espandibili, ricorrenza temporalmente proporzionale, copertura e grafico complessivo; dettaglio incidente e presentazione gerarchica di dump confermati e candidati; ricerca guidata; coerenza dell'intera applicazione. Mancano i relativi rendering Light/Dark, confronti e prove adattive, oltre alle verifiche manuali Narrator e DPI fisici. Le schermate esistenti restano quelle del checkpoint precedente, salvo la rimozione di un'etichetta di implementazione in Salute.

## Verifica e profilo isolato

La fixture e i test mirati verificano conteggi, bucket, etichette, navigazione dei gruppi, selezione e nomi accessibili. I test dipendenti dalla precedente disposizione sono stati adattati mantenendo le verifiche comportamentali; la prova sulla copertura ora richiede che venga mostrato anche lo stato completo reale. Suite UI completa: **596/596 superati**, 0 ignorati, dopo le modifiche. Test mirati: **16/16 superati**. I test automatici non attestano da soli la qualità estetica.

Avvio PowerShell dal repository, usando un profilo dati separato:

```powershell
$env:FAULTWITNESS_DATA_DIRECTORY = Join-Path $env:TEMP 'FaultWitness-Stage4C-Final-profile'
dotnet run --no-restore --project .\src\FaultWitness.App\FaultWitness.App.csproj
Remove-Item Env:FAULTWITNESS_DATA_DIRECTORY
```

Il profilo isola i dati applicativi; un'analisi avviata dall'utente continua a leggere le fonti diagnostiche disponibili sul computer.

## Aggiornamento FW-4CF-01 — 20 novembre 2026

Checkpoint parziale completato sul ramo di sviluppo locale, partendo da `2987e1611183032bde494004eeab7cf7df55b03c`. La shell usa un'intestazione più compatta e una navigazione a icone riapribile; Salute ora separa selezione ed espansione, mostra colonne esplicite e sincronizza l'ispettore con il gruppo scelto. Tornando dal dettaglio incidente si ripristina il focus sull'occorrenza. Restano invariati i contratti dei controlli e delle modalità Essenziale/Avanzata.

La verifica mirata finale è **23/23 superata**; build Avalonia riuscita con 0 avvisi e 0 errori. Le prove includono tastiera e puntatore, ritorno dal dettaglio, cambio di larghezza senza uscire da Salute, temi System/Light/Dark, movimento ridotto, otto lingue, percorsi Home/Analizza/Incidente e una timeline virtualizzata con 798 occorrenze sintetiche. La suite completa non è stata rilanciata: **596/596** rimane la baseline storica di questo HEAD.

I rendering e i confronti aggiornati per FW-4CF-01 sono in `artifacts/stage4c-final/rendered/fw-4cf-01/`; la cartella `artifacts/` è esclusa dal versionamento e i file restano locali. La nota con l'elenco e le dimensioni è `docs/faultwitness-next-tappa4cf-fw-4cf-01.md`. Narrator e DPI fisici non sono stati verificati. Questo checkpoint non avvia il blocco successivo: timeline proporzionale, grafico complessivo e copertura temporale restano aperti, così come dettaglio incidente, ricerca guidata e rifinitura trasversale.

## Aggiornamento FW-4CF-01-R1 — 20 novembre 2026

Il ciclo correttivo R1 è completato partendo da `3265cbd44edf81c21d1e396be336a3482f6d9d21`. Le intestazioni e i campi effettivi delle righe sono allineati anche con scrollbar, la vista compatta usa tutta la larghezza disponibile e il conteggio resta visibile in tedesco a 560×900. Sono stati rimossi l'hint sulla virtualizzazione e la dicitura di copertura vuota senza analisi. Il gesto interrotto sulla disclosure riproduceva e lasciava attivo il blocco della selezione; perdita di focus/cattura e rilascio del tasto ora lo azzerano.

Build UI riuscita (0 avvisi, 0 errori); test mirati distinti: **17/17 superati** (`Stage4CFinalVisualTests` 8/8, rendering locale 1/1 su 8 lingue × 3 temi, chiavi di localizzazione 8/8). I rendering e i confronti Light/Dark aggiornati sono in `artifacts/stage4c-final/rendered/fw-4cf-01-r1/`; i dettagli e il confronto con Unified sono in `docs/faultwitness-next-tappa4cf-fw-4cf-01-r1.md`. Narrator e DPI fisici restano da verificare. FW-4CF-02 non è iniziato.
