# FW-4CF-02 — timeline e copertura di Salute

- Data: 20 novembre 2026
- Ramo di sviluppo locale
- HEAD iniziale: `338353c53c58319c6586f21e929ade239c336d7c`
- Stato: checkpoint locale completato; nessun push o merge.

## Risultato

Salute usa una sola scala UTC per ricorrenze, andamento e corsie delle fonti. Intervalli e bucket hanno confini esatti; DST ed eventi agli estremi sono gestiti senza spostamenti artificiali. I marcatori che collidono mostrano il conteggio e la lista virtualizzata conserva tutti gli incidenti con ID e data UTC. I bucket contano incidenti distinti, mostrano la distribuzione e il massimo di gravità separatamente e aprono Incidente con il filtro esistente. Barre neutre evitano che un evento grave faccia apparire grave l'intero bucket.

Le corsie restano separate per fonte e canale, ritagliano soltanto agli estremi dichiarati e mantengono visibili stati, lacune e intervalli ignoti. Import senza estremi non riceve una finestra inventata; gli incidenti fuori dall'intervallo noto restano raggiungibili e la finestra visualizzata si estende con un avviso. Nessun incidente osservato continua a indicare una copertura insufficiente quando le fonti non sono complete. Valori precisi e limiti sono disponibili nelle alternative testuali e nei dettagli espandibili.

Il rendering wide mostra gruppi, grafico, ispettore e copertura; nel layout compatto l'ispettore si impila sotto. Sono conservati la geometria R1, la selezione e l'espansione indipendenti, il ritorno dal dettaglio, i filtri Incidente e le destinazioni esistenti. La Home non cambia i propri dati o filtri. Le etichette sono presenti nelle otto lingue.

## Rendering e confronto

Le immagini Avalonia, generate soltanto con fixture sintetiche, sono in `artifacts/stage4c-final/rendered/fw-4cf-02/`:

- `health-it-Light-1440x900.png`, `health-it-Dark-1440x900.png` — fixture 3 incidenti, 2 gruppi, 8 record; un gruppo espanso e ispettore.
- `health-it-Light-1280x800.png`, `health-it-Light-900x1000.png`, `health-it-System-1440x900.png` — ridimensionamenti e tema System.
- `health-dense-de-Light-560x900.png` — 800 incidenti sintetici, tedesco, layout compatto, collisioni aggregate.
- `health-no-analysis-it-Light-1440x900.png`, `health-zero-incidents-it-Light-1440x900.png`, `health-import-unknown-window-it-Light-1440x900.png` — stati distinti senza analisi, analisi vuota e import senza limiti temporali.
- `compare-unified-vs-fw-1440x900-light.png` e `compare-unified-vs-fw-1440x900-dark.png` — confronto affiancato a dimensioni e tema corrispondenti.
- `compare-unified-vs-fw-900x1000-light.png` — confronto compatto a dimensioni, tema e lingua corrispondenti.
- `compare-unified-vs-fw-1280x800-light.png` e `compare-unified-vs-fw-560-dense-de.png` — mostrano anche le dimensioni originali delle immagini; la tavola Unified disponibile è 900×1000 e usa italiano e una fixture piccola, quindi non è un confronto a pari viewport/densità.

Unified è un prototipo, non un flusso applicativo. Il confronto mantiene gruppi a sinistra, ispettore a destra e copertura visibile. La sua tavola mostra inoltre una famiglia senza incidenti che non esiste nel risultato reale: Salute mostra solo le due famiglie supportate dai tre incidenti e otto record della fixture. In FaultWitness il grafico proporzionale e i dati accessibili sono operativi; la pagina è scorrevole, quindi a 1280×800 e 560×900 i contenuti inferiori richiedono scorrimento.

## Verifica e limiti

- Build UI e test mirati: **26 superati, 0 falliti** (`HealthTimelinePresentationTests`, `Stage4CFinalVisualTests`, `UnifiedDashboardTests`). La regressione copre coordinate e collisioni, confini e ora legale, 800 incidenti con gravità mista, copertura con lacune/limiti ignoti, import, zero incidenti, isolamento dai filtri Home e navigazione filtrata.
- Cattura Avalonia: **1/1 superata**, producendo le nove schermate elencate sopra. Immagini Light, Dark, System, 1280×800, 900×1000, 560×900, stati vuoti e import controllate a piena risoluzione; confronti Light/Dark e compatto rivisti.
- La suite completa non è stata eseguita. Narrator e DPI su display fisico restano da verificare. Il rendering a 1280×800 e quello denso a 560×900 sono scorrevoli.
- Le modifiche riguardano presentazione Avalonia, localizzazione e test. Motore, collector, regole, correlazioni, parser, dati persistiti, export, beta.4 e host Windows non sono stati modificati.
