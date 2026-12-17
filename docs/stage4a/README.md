# FaultWitness Next · Tappa 4A

## Ambito e riferimenti

I cinque prototipi in questa cartella sono immagini di progetto, non schermate funzionanti. Tutti i dati, nomi, date e conteggi sono sintetici. `prototypes.html?view=essential|advanced|health|incident|navigation` riproduce le cinque tavole; i PNG sono esportazioni statiche. `incident-implemented*.png` sono invece rendering headless dell'effettiva UI Avalonia con una fixture sintetica, nei due temi.

La trascrizione Prodigeek e tutti gli otto screenshot allegati mostrano una vista semplice, una avanzata, righe raggruppate e apribili, indicatori e ricorrenze sulla riga. Si riprendono la leggibilità e il passaggio graduale al dettaglio, non il marchio o le promesse diagnostiche. Il pannello Microsoft PC Manager è un riferimento secondario per accessi rapidi. Posta e operazioni di pulizia sono fuori ambito. Le indicazioni del piano allegato descrivono la roadmap; prevale il perimetro esplicito 4A.

## Sistema visivo e contratti

- **Gerarchia:** titolo pagina, frase di contesto con intervallo e origine, titoli sezione, titolo riga, metadati. Un solo titolo principale; descrizioni brevi e a capo. Riutilizzare i token tipografici e `page-title`, `level-one`, `row-title`, `metadata` esistenti.
- **Densità:** spazi dei token `primitive.space.*`; card per gruppi logici, righe separate da un solo divisore. Non inserire una card dentro ogni riga. L'implementazione aggiunge `inset-row` per disclosure dentro un gruppo e `inline-status` per etichetta e pallino senza bordo aggiuntivo. Riutilizza `SurfaceCard`, `semantic-disclosure`, i token e le risorse dei temi.
- **Semantica:** `diagnostic-status-dot` usa `verified` verde solo per regolarità verificata; `attention` ambra per approfondimento; `significant` rosso per un problema documentato; `unknown` grigio per copertura o valore non verificabile; `information` blu per informazione. Ogni pallino è accompagnato dal testo localizzato e da un nome accessibile; il colore non è il solo segnale. Una preferenza attiva/disattiva è un valore neutro, non un giudizio. Un'evidenza negativa non implica che il sistema sia sano: non colorarla di verde automaticamente.
- **Icone:** segni lineari semplici, usati insieme a etichette; usare icone esistenti o vettori locali coerenti, senza dipendere da emoji o dal colore. I simboli nei prototipi sono segnaposto visivi, non risorse definitive.
- **Azioni e navigazione:** un'azione primaria contestuale, secondarie distinguibili e ritorno sempre disponibile. Riutilizzare `primary-action`, `secondary-action`, `subtle-action` e selezione della shell; focus visibile e target utilizzabili da tastiera. L'icona di apertura deve riflettere lo stato espanso.
- **Timeline:** una riga per famiglia o gruppo, con intervallo esplicito e marcatori proporzionali al tempo di incidenti effettivamente correlati; testo con numero e ultima occorrenza e lista accessibile degli orari. Non trattare più record della stessa occorrenza come incidenti distinti, né etichettare una semplice vicinanza temporale come causa. I grafici nelle tavole sono illustrativi; il dettaglio specifica quando include un evento distinto.
- **Stati della pagina:** caricamento con testo e progresso, annullamento se disponibile; errore con messaggio comprensibile, dettaglio tecnico espandibile e riprova quando possibile; vuoto distinguendo analisi non avviata, nessun incidente nell'intervallo e fonti non disponibili. Un risultato vuoto con copertura parziale non significa che il PC sia sano. Conservare risultati precedenti solo se marcati come tali.
- **Temi e movimento:** risorse dinamiche esistenti Light, Dark e System; nessun nuovo colore rigido in Avalonia. Le transizioni restano vincolate a `motion-enabled`, disattivate in Reduced Motion. I prototipi HTML sono illustrazioni light, non implementazioni dei temi.

## Navigazione e modalità

La shell esistente resta operativa e invariata: Home, Analyze, Incidents, History, System e Settings, con relativi percorsi di ricerca, dettaglio, export, cattura e sottopagine. La mappa dei prototipi è una destinazione futura, non un insieme di pulsanti aggiunti in 4A:

| Destinazione prevista | Percorso / disponibilità |
| --- | --- |
| Panoramica | Home esistente; nuova composizione in 4B |
| Diagnostica e incidenti | Analyze e Incidents esistenti, senza nascondere ricerca, dettaglio, export o cattura |
| Salute del sistema | Nuova superficie in 4B, solo quando collegata a dati reali |
| Sistema e configurazione | System esistente; configurazione estesa in tappa successiva |
| Programmi, Archiviazione, Manutenzione | Future: nessuna voce navigabile vuota |
| Cronologia e Impostazioni | Destinazioni esistenti, sempre raggiungibili |

La selezione della destinazione è indipendente dalla modalità di presentazione. Essenziale mostra sintesi, problemi prioritari e prossimo passo; Avanzata espone filtri, copertura, fonti e dettagli sullo stesso risultato. La modalità è uno stato di presentazione, non un altro motore: non duplica servizi, collector, dati, correlazione, regole o export. Conservarne il contesto condiviso (risultato, intervallo, filtri compatibili, selezione e disclosure dove possibile) quando cambia; il cambio non lancia una nuova raccolta. I dettagli restano raggiungibili anche dall'essenziale. Localizzare etichette e nomi accessibili in tutte le otto lingue prima di esporre il selettore.

## Nota operativa per Tappa 4B

1. Partire da `HomeView.axaml`, presentazioni e `MainViewModel` esistenti, `IncidentDetailPresentation`, `IncidentsView` e componenti condivisi. Mantenere i percorsi correnti e riusare `ScanResult`, incidenti, pattern e copertura già prodotti da Core/Rules; non introdurre un secondo modello diagnostico o raccolte automatiche aggiuntive.
2. Home essenziale: ultima analisi e ambito; gruppi prioritari con stato testuale e ultimo evento; prossimo controllo sostenuto dalle evidenze; copertura parziale visibile. Home avanzata: stessi dati e selezione, conteggi distinti di record/incidenti/gruppi, filtri e accesso alle fonti. I numeri delle tavole non sono soglie o regole di priorità.
3. Salute: raggruppare solo secondo associazioni già supportate, mostrando famiglia, numero di incidenti, ultima occorrenza e timeline; espansione con spiegazione, limiti, fonti e collegamenti ai singoli incidenti. Se la correlazione non è dimostrata presentare elementi separati. Copertura e assenza dati devono restare esplicite; nessun punteggio complessivo.
4. Aggiungere la voce Salute solo insieme a una pagina realmente funzionante. Mantenere Analyze, Incidents, History, System, Settings e tutte le loro azioni raggiungibili; il raggruppamento della navigazione è progettuale e va collegato senza perdere percorsi esistenti. Nessuna nuova voce per funzioni successive.
5. Implementare tutte le nuove stringhe nelle otto lingue; verificare Light/Dark/System, Reduced Motion, tastiera, nomi e stati accessibili, testi lunghi, scala DPI e finestre strette. Testare casi sintetici: nessuna analisi, nessun incidente con copertura completa/parziale, sorgente negata, più record per un incidente, due incidenti distinti vicini, ricorrenza verificata, dati importati e cambio modalità senza perdita di contesto. Limitare i test alle superfici interessate.

## Implementazione 4A e limiti

In `RedesignStyles.axaml` sono stati introdotti gli stili condivisi `inset-row` e `inline-status`, applicati ai fatti, alle fonti e alle righe temporali nel dettaglio e alle etichette delle evidenze. Rimangono riutilizzati gli indicatori semantici già esistenti; non è stato creato un nuovo controllo completo né implementata una timeline funzionante. Le fondamenta della navigazione consistono nella mappa e nel contratto di modalità qui sopra, insieme alla shell esistente: nessuna migrazione del router o selettore di modalità è stata implementata. Nessuna Home o pagina Salute nuova è stata implementata. I prototipi sono statici e rappresentano la direzione di progetto, non una verifica di interazione o accessibilità.
