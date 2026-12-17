# FW-4CF-01 — shell e struttura di Salute

- Data: 20 novembre 2026
- Ramo di sviluppo locale
- HEAD iniziale: `2987e1611183032bde494004eeab7cf7df55b03c`

## Esito

Checkpoint completato per l'intestazione e la navigazione della shell, la struttura di Salute e il suo ispettore. Le righe distinguono stato, gravità osservata, incidenti distinti, ultima occorrenza e ricorrenza disponibile. Selezione ed espansione sono comandi separati; l'espansione espone fatti e limiti già presenti nei dati. L'ispettore segue la selezione, include fonti, prossimo controllo, copertura e comandi per le occorrenze. Rientrando dal dettaglio, la pagina ripristina il focus sull'occorrenza aperta.

La shell usa un'intestazione superiore più compatta; a larghezza ridotta la navigazione può essere riaperta e i nomi accessibili restano esposti. A larghezza non ampia l'ispettore si impila dopo le righe. Il cambio di modalità non avvia raccolte e resta invariato l'ambito dei controlli esistenti. Non sono stati aggiunti famiglie o incidenti dimostrativi.

## Rendering e confronto

Output Avalonia sotto `artifacts/stage4c-final/rendered/fw-4cf-01/` (cartella ignorata da Git, mantenuta localmente):

- `health-it-Light-1440x900.png` — 1440×900, fixture, riga espansa e ispettore.
- `health-it-Dark-1440x900.png` — 1440×900, fixture, tema scuro.
- `health-it-Light-900x1000.png` — 900×1000, layout compatto con ispettore impilato.
- `health-it-Light-1280x800.png` — finestra 1280×800.
- `health-many-de-Light-560x900.png` — tedesco, 560×900, 800 incidenti sintetici; la famiglia più numerosa ha 798 occorrenze nel suo elenco virtualizzato.
- `health-no-analysis-it-Light-1440x900.png` — nessuna analisi, nessuna famiglia mostrata.
- `compare-unified-vs-fw-1440x900-light.png` e `compare-unified-vs-fw-1440x900-dark.png` — tavola Unified e rendering FaultWitness affiancati alle stesse dimensioni.
- `compare-unified-vs-fw-900x1000-light.png` — confronto alla risoluzione della tavola Unified stretta.

La fixture FaultWitness è sintetica: 3 incidenti, 2 gruppi con incidenti e 8 record associati, più la famiglia esistente senza incidenti che segnala copertura insufficiente. Usa copertura completa, parziale e non disponibile. Non contiene dati personali. Il confronto usa le tavole `docs/stage4a-final/unified-health-light.png`, `unified-health-dark.png` e `unified-health-900-light.png`.

Alle dimensioni 1440×900, entrambe le viste collocano i gruppi a sinistra e i dettagli del gruppo selezionato a destra, con una riga espansa e selezione visibile. FaultWitness aggiunge intestazioni per gravità e ultimo evento, oltre a una colonna di ricorrenza che conserva la granularità già esistente. La vista locale ha più altezza nelle righe e usa la copertura complessiva sotto la sezione dei gruppi; sul bordo inferiore a 900 px se ne vede l'inizio e il resto rimane raggiungibile scorrendo. A 900×1000 l'ispettore si impila sotto le famiglie e la pagina resta scorrevole. Unified mostra la copertura come grafico laterale; questo checkpoint non cambia tale rappresentazione né introduce la nuova timeline proporzionale prevista per il blocco successivo.

Ho controllato visivamente i PNG Light, Dark, 900×1000, compatto tedesco e senza analisi. La lista larga mostra 798 occorrenze nella famiglia selezionata ma realizza solo gli elementi visibili nel controllo con altezza limitata.

## Verifiche

- `dotnet build .\src\FaultWitness.App\FaultWitness.App.csproj --no-restore -m:1 -nodeReuse:false --verbosity minimal` — riuscita, 0 avvisi, 0 errori.
- Test mirati UI — **23/23 superati**, 0 ignorati. Coprono selezione/espansione con tastiera e puntatore, focus al ritorno dal dettaglio, navigazione compatta, cambio larghezza durante la pagina, tutte le 8 lingue con temi System/Light/Dark, movimento ridotto, Home, Analizza, Incidente, dettaglio, stati di navigazione, larghezze compatte e lista virtualizzata.
- Suite UI completa non rilanciata; 596/596 resta la baseline storica del HEAD iniziale.
- Verifiche manuali in app Windows, Narrator e DPI fisici: **non effettuate**.

Il blocco successivo non è iniziato. Restano la timeline proporzionale, il grafico complessivo e la copertura temporale di Salute; seguono dettaglio incidente/minidump, ricerca guidata e verifica trasversale finale.
