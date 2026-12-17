# FaultWitness Next · studio 4A v2

## Come confrontare

Aprire [confronto.html](confronto.html): le tre colonne accostano la stessa schermata e rimandano alle tavole navigabili. Ogni PNG misura 1440 × 900. La direzione B include tutte le otto schermate in Light e Dark; A e C includono le tre schermate principali. I link di dettaglio/ricerca da A o C portano esplicitamente alla corrispondente tavola B, perché queste viste non sono state progettate separatamente per A e C. Le schermate B di Sistema e Archiviazione sono accessibili dalla galleria, non da voci di navigazione attive.

Il prototipo HTML è una simulazione statica: collegamenti tra tavole, cambio modalità Home e tema funzionano; pulsanti di analisi, filtri, barre, disclosure e opzioni non interrogano dati e non simulano un risultato. Il layout è disegnato per 1440 × 900; si può scorrere verticalmente se necessario. Non è un'applicazione accessibile o adattiva verificata: sono specifiche per l'implementazione. **Nessuna schermata rappresenta dati reali o capacità già implementate.**

### Fixture comune

Analisi locale di esempio conclusa il 17 novembre alle 11:05, finestra di sette giorni a partire dal 10 novembre: due arresti di RenderBench il 10 alle 18:20 e il 17 alle 10:42, ipoteticamente correlati, 3 record associati a ciascuno; un riavvio inatteso distinto il 16 alle 21:16, con 2 record. Totale: **3 incidenti, 2 gruppi, 8 record**. La classificazione illustrativa è 2 da approfondire e 1 significativo; la gravità sintetica associata è rispettivamente moderata, moderata ed elevata. Stato e gravità sono distinti, non una conversione automatica. Event Log copre l'intervallo, WER dal 13 novembre e Reliability non è disponibile. Il tratteggio significa dati non disponibili, non zero incidenti. Le barre giornaliere mostrano gli incidenti per giorno; la marcatura nella riga rappresenta i due arresti dell'app, non tutti i record. Il dettaglio di RenderBench usa 0xC0000005 come esempio e non attribuisce la causa a CanvasRuntime.dll. Tutti i dati di Sistema e Archiviazione sono esempi indipendenti. Le percentuali di lunghezza delle barre di copertura sono illustrative, non un calcolo da dati effettivi a granularità oraria.

## I tre concept

- **A · Native Premium:** rail con etichette, gerarchia e superfici sobrie, primo quadro con risultato e azione affiancati. Avanzata riunisce conteggi, distribuzione temporale, copertura e gruppi; Salute usa righe e una sintesi laterale. È familiare e implementabile, ma alcune zone restano convenzionali e poco distintive.
- **B · Diagnostic Command Center:** accento strumentale, vista essenziale guidata, avanzata con filtri, quadro temporale a tutta larghezza utile e distribuzione/coprertura affiancate; Salute presenta elenco, ricorrenza sulla riga e ispettore contestuale. Offre lettura investigativa senza cambiare motore. Rischi: maggiore complessità, spazio richiesto, possibile effetto dashboard e ispettore eccessivo per principianti.
- **C · Consumer-first Intelligence:** navigazione superiore, sintesi in linguaggio naturale, sequenza «cosa è successo / cosa puoi fare»; avanzata passa da racconto a dati. È più rassicurante ma meno scalabile oltre poche destinazioni, usa più spazio per il testo e rischia di nascondere profondità o apparire come una pagina web.

**Raccomandazione: B, temperato dalla gerarchia e dal linguaggio di C e dalla disciplina nativa di A.** Conservare in essenziale la guida e la copertura di B/C; in avanzata adottare i grafici e l'ispettore di B, con un solo bordo per sezione e controllo dello spazio. La proposta è una preferenza, non una decisione definitiva: la scelta spetta all'utente. L'icona a scudo/impulso e l'accento petrolio sono una proposta di identità, ancora da verificare per unicità e leggibilità a piccole dimensioni; non implicano protezione o diagnosi automatica.

## Matrice di valutazione

Valutazione progettuale soggettiva da 1 a 10, non un test con utenti. **Costo: 10 = minore costo relativo**, considerando soltanto la UI futura, non nuove fonti o regole. I valori non misurano l'accessibilità effettiva.

| Criterio | A | B | C | Motivazione |
| --- | ---: | ---: | ---: | --- |
| Qualità estetica | 8 | 8 | 8 | A è misurato; B più caratterizzato; C più editoriale. |
| Identità visiva | 7 | 9 | 8 | B associa rail, accento e lettura temporale; il marchio resta da validare. |
| Facilità d'uso | 8 | 7 | 9 | C guida meglio; B richiede espansione progressiva ben progettata. |
| Densità informativa | 7 | 9 | 6 | B privilegia confronto e contesto; C sacrifica densità. |
| Visualizzazioni | 7 | 9 | 7 | B le integra con copertura e dettaglio; tutti richiedono grafici reali. |
| Accessibilità potenziale | 8 | 7 | 8 | B richiede più lavoro su tabelle/grafici; nessun concept è ancora validato. |
| Scalabilità futura | 8 | 9 | 6 | Rail e ispettore B ospitano nuove aree; la barra superiore C è limitata. |
| Fattibilità tecnica | 9 | 7 | 8 | Controlli nativi per A/C; B richiede grafici e selezione sincronizzata. |
| Costo di implementazione | 9 | 6 | 8 | B richiede componenti temporali accessibili e layout adattivi. |
| Evidence-first | 9 | 9 | 8 | B rende fonti e limiti visibili; C deve evitare sintesi troppo rassicuranti. |

## Sistema visivo proposto

- **Tipografia:** carattere di sistema con fallback per le otto lingue; titolo pagina 28–32 DIP, sezione 17–20, corpo 14–16, metadati normalmente 13–14. Non trasformare le maiuscole decorative in intestazioni accessibili. Nessun testo essenziale solo a 11–12 DIP come in alcune tavole: è un limite del prototipo da correggere in Avalonia. Mai imporre altezze fisse che taglino traduzioni o zoom.
- **Griglia e densità:** unità 4 DIP, margini principali 24–32, spazi tra gruppi 16–24, righe 48–56 minimi secondo contenuto. Una superficie per regione logica; divisori leggeri nelle liste, niente cornice per ogni valore. I valori sono proposte, da confrontare con i token correnti e verificare con DPI e testi lunghi.
- **Marchio e icone:** simbolo vettoriale geometrico con segno temporale, testo FaultWitness; icone a tratto uniforme 18–20 DIP affiancate da testo. Disegnare come `PathIcon`/`Geometry`, non font di emoji. Verificare le licenze e la riconoscibilità prima dell'adozione definitiva.
- **Palette:** accento petrolio per selezione/azione, non per severità. Verde = verifica regolare; ambra = approfondimento; rosso = problema significativo documentato; grigio = sconosciuto/non disponibile; blu/neutro = dato o preferenza. Etichetta, forma e stato accessibile accompagnano il colore. Una funzione disattivata non diventa automaticamente un problema. Colori esatti del prototipo sono indicativi e richiedono verifica del contrasto su entrambi i temi.
- **Navigazione e azioni:** rail con etichette e selezione persistente; riduzione progressiva sotto larghezze da verificare, con espansione e nome accessibile. Destinazioni future non navigabili. Una primaria per contesto, secondarie visivamente subordinate; hover, pressed e focus distinguibili anche senza colore, target generosi e ordine tab coerente. In HTML alcuni elementi non sono controlli reali.
- **Espansione:** intestazione riga interamente attivabile, chevron, stato aperto/chiuso comunicato a Narrator; espansione in linea o ispettore a seconda dello spazio, senza perdere selezione. Link a incidente e fonte devono indicare la destinazione.
- **Profondità:** separare livelli con superficie e spaziatura; massimo una linea o ombra discreta per sezione, niente pannelli dentro pannelli salvo reale relazione. Nessuna sfocatura/acrylic necessaria.
- **Feedback:** analisi in corso con testo, avanzamento se noto e annullamento disponibile; errore con recupero e dettaglio tecnico espandibile; distinguere «mai analizzato», «nessun incidente nel periodo verificato» e «fonte non disponibile». Risultati precedenti identificati come tali. Annunci `LiveSetting` non ripetitivi; Reduced Motion elimina transizioni non essenziali.

## Contratto dei grafici

1. **Andamento:** barre su intervalli espliciti con asse zero e unità «incidenti»; più eventi nello stesso bin si sommano. Nei periodi di mancata copertura non interpolare zero. Timeline e legenda hanno alternativa tabellare completa.
2. **Distribuzione:** conteggio di incidenti classificati nelle categorie realmente disponibili, più sconosciuti quando presenti; testo e numeri accompagnano i segmenti. Mai usare il numero di record come severità o punteggio di salute.
3. **Ricorrenza:** marcatori per singola occorrenza su asse coerente con il filtro; numero, primo/ultimo e accesso a elenco di date; raggruppare solo con correlazione supportata, distinguendo eventi non correlati. Più record per incidente si aprono nel dettaglio dell'incidente.
4. **Copertura:** intervalli per fonte sulla stessa scala temporale della vista, distinguendo completo, parziale, non disponibile e non esaminato; sovrapposizione o più intervalli restano espliciti. Specificare fuso orario e confini dell'intervallo. Gli spazi non osservati non equivalgono a zero.
5. **Navigazione e accessibilità:** 24 ore, 7, 30, 90 giorni rispettano la copertura effettiva; i periodi più lunghi restano parziali se mancano fonti. Tastiera per selezionare bin/marcatori, focus visibile, nome con data/ora, numero e stato, pannello dettagli sincronizzato e tabella equivalente per Narrator. Nessun affidamento esclusivo su tooltip o colore. Raggruppare visivamente marcatori sovrapposti senza perdere gli eventi sottostanti.

## Specifica per la Tappa 4B, dopo la scelta dell'utente

- Non avviare 4B sulla base di questa raccomandazione finché la direzione non è scelta. Usare i risultati, incidenti, pattern, copertura e selezione già esistenti, in particolare `MainViewModel`, `AppPage`, `HomeView`, `IncidentsView` e `IncidentDetailPresentation`. Nessuna duplicazione di collector, regole, storage o export. Mappare esplicitamente conteggi e classificazioni dai contratti esistenti: se una classificazione o correlazione non è sostenuta, usare stato sconosciuto o righe distinte.
- Essenziale: quadro con limite delle fonti, ultimo orario, primaria di analisi, massimo pochi problemi prioritari con motivazione e un prossimo passo verificabile. Dettagli e ricerca restano raggiungibili. Avanzata: filtri, conteggi distinti, timeline ampia, copertura e selezione connessa a fonti/artefatti. Cambiare modalità preserva risultato, intervallo, selezione e filtri compatibili; non avvia una raccolta.
- Salute: riutilizzare gruppi supportati dal modello, non inferire una causa. Lista con famiglia, numero di incidenti, ultima occorrenza e marcatori; espansione/ispettore per contesto, limiti, fonti e collegamenti ai singoli incidenti. Conservare ricerca, dettaglio, export, cattura, System, cronologia e impostazioni.
- **Fattibilità Avalonia:** `Application.cs` già carica `FluentTheme`, dizionari Light/Dark, token e stili; `SurfaceCard`, `MetricCard`, `semantic-disclosure`, `inset-row`, `inline-status` e selezione shell costituiscono la base. `Grid`, `ItemsControl`, `Expander`, `Button`, `PathIcon` e risorse dinamiche possono costruire il layout. L'ispettore può usare griglie e vista selezionata, ridisposta sotto la lista a larghezza stretta. Il grafico richiede un controllo dedicato o composizione di controlli con alternativa tabellare, automazione, scala e gestione di serie lunghe: non è ancora presente né verificato. Evitare animazioni costose, blur o librerie grafiche nuove finché non motivate.
- Non è stato creato un rendering sperimentale Avalonia: la fattibilità è una valutazione architetturale, non una prova visiva di parità con HTML. I PNG non dimostrano contrasto, DPI, Narrator o comportamento alle otto lingue. Il controllo grafico, la persistenza di selezione e le prestazioni con molti eventi sono i costi e rischi principali.
- In 4B creare risorse localizzate per tutte le otto lingue e test mirati per conteggi vs record, gruppo verificato/non verificato, intervalli vuoti e parziali, eventi sovrapposti, timezone, selezione e passaggio modalità, import, tastiera/Narrator, Light/Dark/System, Reduced Motion, DPI e stringhe lunghe. Prevedere viewport strette con contenuti scorrevoli, non tagliati, e controlli senza dimensioni fisse. Non includere le future funzionalità di Sistema/Archiviazione.

## Riferimenti effettivamente consultati

- Tutti gli otto screenshot allegati e la trascrizione Prodigeek: vista semplice, schermate Salute con righe espanse e marcatori, Panoramica, Primo avvio e Pulizia; lo screenshot PC Manager è un riferimento visivo secondario. Ripresi gerarchia, sintesi e progressione; escluse copie del marchio e pretese diagnostiche.
- Microsoft Learn, [NavigationView](https://learn.microsoft.com/en-us/windows/apps/design/controls/navigationview) e [tipografia Fluent](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/typography): immagini ed esempi dei pattern di navigazione, gerarchia e adattamento. Sono linee guida WinUI, non prove di identica disponibilità in Avalonia.
- [Grafana time series](https://grafana.com/docs/grafana/latest/visualizations/panels-visualizations/visualizations/time-series/) e [annotazioni](https://grafana.com/docs/grafana/latest/visualizations/dashboards/build-dashboards/annotate-visualizations/): esempi di asse temporale, punti/barre e lacune. Adattati a eventi discreti e copertura, senza adottare una dashboard generica.
- [DevToys, esempio di interfaccia](https://www.genbeta.com/desarrollo/devtoys-navaja-suiza-utilidades-para-programadores-windows-11-10-lanza-su-version-1-0): schermata della navigazione categorizzata. [Documentazione DevToys](https://devtoys.app/doc/articles/extension-development/guidelines/UX/create-a-tool-with-a-gui.html): coerenza tramite componenti condivisi.
- [UniFi, documentazione Traffic Flows](https://help.ui.com/hc/en-us/articles/32201256219799-Traffic-Flows-and-Traffic-Logging-in-UniFi-Network): consultata la descrizione del pannello contestuale e dei limiti di disponibilità, non una sessione reale dell'app.
- [AIDA64 SensorPanel](https://www.aida64.com/user-manual/sensorpanel/sensorpanel-manager) e [HWiNFO, discussione sull'estensione delle tabelle sensori](https://hwinfo.com/forum/threads/is-there-a-screenshot-option-for-sensors-page.8917/): consultate descrizioni di densità e personalizzazione, non le app in esecuzione. Nessuna metrica sensore è stata aggiunta.
- Linear, Raycast e Windows Reliability Monitor sono noti come riferimenti generali ma **non sono stati esaminati direttamente nelle rispettive interfacce** in questa revisione; non si attribuiscono loro scelte specifiche. Non è stata eseguita una comparativa d'uso o una validazione con utenti.
