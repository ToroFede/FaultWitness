# FaultWitness 1.0 Preview 1

La prima anteprima pubblica riguarda Windows 11 x64. Include il riepilogo minimo, la verifica delle prove brevi e la distinzione tra gruppo ricorrente e coppia selezionata. La cattura con privilegi elevati è disabilitata. Per la verifica della distribuzione consulta [VALIDATION.md](VALIDATION.md). Le note successive riguardano le versioni interne e i loro limiti.

# FaultWitness 1.0 · verifica locale

## Sesta anteprima · 17 dicembre 2026

Il protocollo diagnostico è in [CONTROL-CASES.md](CONTROL-CASES.md). La consegna locale riporta commit, risultati e limiti in `artifacts/v1/CONSEGNA6.md` e `artifacts/v1/final6/VALIDATION.md`. I dati qui sotto restano il riferimento storico della quinta.

## Quinta anteprima · 17 dicembre 2026

Il riferimento della distribuzione è `2efad5ed152a86995f1fa855c7808b97d7067bcb`. La quarta anteprima resta disponibile per confronto. [Verifiche e impronte](VALIDATION.md) e [condizioni di rilascio](RELEASE.md) descrivono questa consegna.

Il dettaglio spiega perché confronta due episodi, indica la provenienza e separa cambiamenti, riscontri e informazioni mancanti. Una firma già osservata nella versione precedente limita l’ipotesi di una prima comparsa dopo l’aggiornamento. Il codice di arresto e il prossimo controllo concordano in Panoramica, Salute e dettaglio.

Per un arresto o un blocco locale si può seguire un problema alla volta, con adesione esplicita. Cronologia permette di confrontare le sessioni prima e dopo un intervento. Una prova troppo breve, una copertura incompleta e più modifiche simultanee limitano le conclusioni. L’osservazione della singola app termina al cambio pagina o entro 30 minuti. I report importati restano separati.

Le sei suite Release su sorgenti sintetiche hanno superato 1.403 prove. Tre controlli su registri e inventario reali sono rimasti esclusi. Sei pacchetti verificati, esecuzione nativa su Windows x64, migrazione di un profilo sintetico dalla quarta anteprima e reimportazione verificate su copie isolate. La raccolta locale include gli originali, nove confronti visivi, il video campionato e i dati di misura.

Con 800 incidenti e movimento ridotto, 87 salti su 96 entro 16,7 ms in Skia contro 83. Selezione mediana salita da 74,58 a 78,69 ms. Su Windows al 150% e 165 Hz nominali, con animazioni attive, la mediana dei salti fino al completamento del rendering passa da 23,50 a 23,75 ms. Il 95° percentile sale da 26,22 a 30,86 ms. Focus ripristinato 16 volte su 16 in entrambe le versioni. Rimangono da ridurre il costo della prima apertura e i ritardi sui salti ampi.

Restano aperte le verifiche di accuratezza su casi autorizzati, le prove assistive e su sistemi puliti, le funzioni privilegiate in laboratorio dedicato, le altre cinque destinazioni native e le decisioni di distribuzione. L’anteprima è locale e senza firma.

## Diario delle revisioni precedenti

17 dicembre 2026 · ramo `release/1.0-local` · base pulita `7c69b7a`. Un solo worktree. Confermati gli antenati 0b6772a, b9bec45, 3e5cf75 e 2987e16. Le cartelle di convalida precedenti restano separate. La prima revisione introduce scala UTC, corsie e geometria adattiva. Ripetuti 26/26 test in Release. Conservare il modello temporale e correggere la gerarchia duplicata e il primo avvio. Confronti in `artifacts/v1/before`.

| Percorso | Criterio | Piattaforma e prova | Stato |
| --- | --- | --- | --- |
| Panoramica e Salute | 3 incidenti, 2 gruppi, 8 record, lacune e selezione | Windows, Stage4CFinalVisualTests e HealthTimelinePresentationTests | Tre incidenti e otto centri verificati |
| Cerca e apri | ieri, ora locale, sintomo, ritorno, prove, prossimo controllo | UI, scenari sintetici e rendering | Report delle 21:14 verificato a 560 × 600, anche su Windows |
| Report | esportazione oscurata e import limitato | Export e Windows, sentinelle | JSON e ZIP riletti, riepilogo nativo ripetibile |
| Inventario | interrogazione in lettura e ricerca | Windows, fixture e vista | Verificato su campioni. Resta la prova su un sistema isolato |
| Spazio e manutenzione | consenso, limiti, sicurezza e ripristino | file creati in isolamento | Scansione e ripristino di copie verificati su Windows |
| Raccolta nativa | journal e IPS, regole e permessi | Linux e macOS, campioni e build | Parser verificati, raccolta su macchine native da eseguire |
| Distribuzione | licenze, rischi, versioni, SBOM, estrazione e avvio | Windows 11 x64 e build incrociate | Sei archivi verificati, avvio su Windows x64 |

## Stato della consegna

**Anteprima locale 1.0.0-preview.1.** Commit dei binari `a7940b6d88f5ee63eab72e1c47e0f7cf9131ab06`. Ambiente iniziale con Avalonia 12.1.1, aggiornato a 12.1.6. SDK 10.0.405 e runtime incluso 10.0.16. [Resoconto delle verifiche](VALIDATION.md) e [scelte di interfaccia](DESIGN.md).

La prova a finestra minima ha guidato l’ultimo intervento. Il primo risultato deve essere raggiungibile immediatamente. La verifica intercetta anche un’azione con il solo bordo tagliato. Le stringhe dei conteggi non richiedono più il plurale con il valore uno. Corretti due testi emersi nel controllo delle lingue e delle famiglie, poi 68/68 prove mirate.

Sul commit finale i sei report contano 1.308 prove superate su 1.308 selezionate, nessuna ignorata fra le selezionate. Escluse tre prove con registri reali. Confrontati 142 moduli, sei manifest e sei inventari. I risultati definitivi sono in `artifacts/v1/candidate4`. La cartella `artifacts/v1/Prova` contiene una copia Windows separata e tre comandi con profili distinti. Nella stessa area si trovano `gallery/index.html` e `packages/SHA256SUMS`. I test e i campioni restano fuori dai pacchetti.

Per proseguire su un runner Linux o macOS isolato, eseguire `python3 scripts/validation/portable-smoke.py` e poi le [prove del pacchetto estratto](PLATFORMS.md). Su Windows pulito iniziare dal report sintetico con profilo nuovo. Occorrono campioni reali autorizzati per DbgHelp, WOW64, WER e Reliability. Il profilo separato da solo non disattiva la raccolta. Prima della distribuzione restano prove con tecnologie assistive, firma e decisioni riportate nella [verifica normativa](REGULATORY.md).

## Cronologia dei checkpoint

I comandi riportati nei checkpoint seguenti documentano i passaggi già eseguiti. Per ripetere una prova usare nuovi nomi di cartella.

## Importazione e protezione dei dati

Checkpoint 49d468d per l’identità del candidato e c565d9e per i provider portatili. Le prove d’importazione e scambio su dati sintetici hanno superato 46 casi su 46. Esclusa la lettura del registro Application anche con selettore vuoto. Il test aggiunto ha individuato una perdita del percorso di una fonte in Evidence.Family, corretta prima della ripetizione. Lettore condiviso per ZIP e JSON, schema 2 additivo e vecchi record con provenienza incompleta. Limite per voce 8 MiB. Se superato, esportare il singolo incidente. Log in artifacts/v1/logs/imports4.txt. Prossimo comando: `dotnet test tests/FaultWitness.UI.Tests -c Release --filter FullyQualifiedName~Stage4CFinalVisualTests`.

## Integrazione desktop

Aggiornati runtime e librerie Microsoft a 10.0.16 e Avalonia a 12.1.6. Asset vettoriale originale e icone native, launcher x64, apertura diretta di un report, cartella di lavoro isolata. Ricerca di ieri alle 21, fuso e ritorno con Esc verificati. Corretto il focus differito che interrompeva l’apertura da tastiera e rafforzata la prova di oscuramento del percorso intero. 27/27 in `artifacts/v1/logs/matrix5.txt`. Prima apertura nativa dell’eseguibile di sviluppo, profilo `artifacts/v1/profiles/first-run`, rapporto generato in 4,94 secondi inclusa uscita.

| Commit | Esito |
| --- | --- |
| 5daa61a, 0fc12f1 | Spazio e manutenzione, 18 prove su file creati dai test. Solo spostamento reversibile di una copia temporanea su Windows. |
| 2e88fb8 | Inventario e programmi, 13 prove mirate e 52 correlate. Nessuna lettura della configurazione personale. |
| f85bebf | Dati Unified con regole effettive e scambio dei report. |
| a211c05, 9184679 | Minidump e WER, 48/48 con campioni sintetici. |
| c994f84 | Migrazione e conservazione per data di salvataggio, ripristino su copie temporanee. |
| 7c816eb | Verifica normativa. Restano scelte di distribuzione. |
| 376fbd4, fcbdda3 | Controlli nativi manuali e pacchetti per sei destinazioni. Prima prova di assemblaggio completata. |

Prossima verifica `dotnet test tests/FaultWitness.UI.Tests -c Release --filter FullyQualifiedName~PreviewVisualTests`. Valutare spazio, dettaglio, contrasto e transizioni prima della build di consegna. Nessun avvio nativo Unix o ARM verificato.

## Contrasto, correlazione e interazioni

Checkpoint 50783c7. Prima convalida estesa in `artifacts/v1/validation0`, 19 difetti di test su quattro progetti, fra cui contrasto con fondale scuro, annunci duplicati, navigazione iniziale, conteggio degli input duplicati e redazione dei metadati. Dopo le correzioni 92/92 e 27/27 in red1 e design1. Correlazione WER differita 508902b, protezione del ripristino 201f61f, esportazione e6925d9, testi 8cf1575, privacy b6266c5 e piattaforme 8a6e1e6. Verifiche su copie temporanee, controlli specifici di accessibilità e scala in matrix8. Selezione, apertura, Esc e riapertura provati in motion3. Corretto lo scarto fra asse e area cliccabile. Le otto aree ora coincidono con i centri attesi in geometry.json. La scelta del periodo successivo conserva i dati già analizzati fino alla nuova raccolta.

Prossimo controllo `dotnet test tests/FaultWitness.UI.Tests -c Release --filter FullyQualifiedName~InteractionTraceTests`. Verificare anteprima dei due file ZIP, rieseguire la matrice finale, confezionare i sei archivi da un commit pulito e provare il pacchetto estratto.

## Report e persistenza

085b84d conserva la selezione alla riapertura di una riga. I lettori verificano identità, dimensioni e limiti di formato prima dell’importazione, con 9785346, bb760d6 e 59b3e5b. Primo controllo del report compresso e delle impostazioni 172/172 in matrix9. La ripetizione del caso importato delle 21:14 ha esposto un handle SQLite mantenuto dal pool dopo la chiusura. Corretta la gestione delle connessioni e riutilizzata la stessa connessione per leggere gli incidenti di ogni analisi. Prove di riapertura, cronologia, rimozione dei risultati e journal 17/17 in matrix12. Documentazione di utilizzo, aggiornamento e sicurezza rivista. I riferimenti storici nei documenti ora usano nomi degli artefatti e revisioni, senza percorsi personali.

Prossimo comando `pwsh -NoProfile -File scripts/validation/Test-LocalPreview.ps1 -Run candidate1`. I test escludono l’esportazione del registro Application del PC e le due classi con fonti reali. Il parser EVTX nativo è esercitato con un file costruito dai test.

## Prima prova di consegna

87891a3, candidate1. Core 29/29, Design 27/27, Rules 332/332, Export 29/29, Windows 224/224, UI 659/662. Una descrizione inglese aveva perso il significato specifico dell’evento. Due test cercavano il tipo di contenitore precedente per una conferma ora adattiva. Ripristinato il significato e verificato lo stesso comportamento e consenso indipendentemente dal contenitore. Separati i conteggi di record e famiglie nella vista Salute. Aggiunto controllo del percorso assoluto del profilo al primo avvio, isolati i lock del runner portabile e limitata la procedura beta al suo ramo di versioni. Prova mirata in matrix13, 80/80.

Prossimo comando `pwsh -NoProfile -File scripts/validation/Test-LocalPreview.ps1 -Run candidate2`. Se positivo, usare `scripts/Build-DesktopPackages.ps1 -OutputRoot artifacts/v1/packages` dalla stessa revisione pulita e verificare la copia estratta su Windows x64.

## Coerenza della manutenzione

403d1f0, candidate2. 1.304 prove superate su 1.304. Nella verifica delle schermate il conteggio delle copie temporanee lasciava fuori il nome storico supportato dalla rinomina. Ora il conteggio e l’anteprima riconoscono entrambi i formati. L’impronta lega il nome generato alla copia da ripristinare. La prova in matrix14 conferma un file di 157 byte, zero byte liberati, rinomina e ripristino senza sovrascrittura. Verifiche mirate 34/34, compresi conflitto tra due anteprime e sostituzione del nome dopo il parcheggio.

Prossimo comando `pwsh -NoProfile -File scripts/validation/Test-LocalPreview.ps1 -Run candidate3`, poi confezionamento da revisione pulita.

## Verifica su Windows nella finestra minima

40a27b6, candidate3. 1.307/1.307, sei pacchetti estratti, inventari e versioni verificati. Prova del launcher e dell’eseguibile su Windows x64, riapertura dello stesso report, cancellazione dal servizio distribuito su una copia di prova, nuova importazione. Verificata anche la finestra nativa 560 × 600 in tema scuro. Ctrl+F ha aperto il report importato. Dopo la ricerca delle 21 era visibile solo il titolo dei risultati. Con lo scorrimento si potevano aprire i dettagli, usare Esc, riaprire con Invio e consultare l’anteprima. Corretti lo scorrimento iniziale, il focus e i conteggi al singolare. Un test ripete il percorso minimo e controlla i bordi dell’azione prima e dopo il ritorno. Il primo tentativo lasciava il bordo fuori di due DIP, corretto e riprovato in matrix17.

## Verifica conclusiva

a7940b6, candidate4. Eseguiti restore bloccato, compilazione Release con analizzatori e verifica delle dipendenze. Avviata una copia di Apri-demo.cmd a 560 × 600. L’azione del primo risultato è visibile e pronta per Invio, Esc riporta al risultato. Verificata anche la riapertura con Invio e l’anteprima del solo incidente. Controllati il ripristino su una copia di prova, l’importazione di un esempio misto e il rifiuto della sovrascrittura. Riferimenti, metodi ed esclusioni sono in [VALIDATION.md](VALIDATION.md). Nessuna pubblicazione o firma.

## Seconda anteprima

Ripartenza dal commit di contenuto a7940b6 con documentazione 31be2dd. Conservati i pacchetti e la galleria della prima anteprima. Confronto sulla stessa macchina a 1280 × 800. Quattro processi per versione, 24 salti per dimensione. Riferimento in `artifacts/v1/base4`. Con 35 incidenti il tempo mediano di scorrimento e rendering è 16,79 ms e il 95° percentile è 31,06 ms. Con 800 incidenti i valori sono 17,34 e 25,97 ms. La suite lunga scalda il processo e non è direttamente confrontabile. Prossime verifiche mirate su lista, selezione, navigazione interrotta e ricomposizione in finestra stretta.

Selezione su otto intervalli, punto di origine, ritorno da tastiera, filtri e annullamento riesaminati. Il test di annullamento durante il salvataggio ha mostrato una notifica di lettura in ritardo. Corretto l’ordine delle fasi e ripetuti i 134 casi mirati. Estesi i dati di inventario su Linux e macOS con prove sintetiche. In Manutenzione la misura del profilo distingue sette categorie e mostra separatamente dimensioni logiche e allocate. Il solo spostamento autorizzabile resta il duplicato verificato delle impostazioni su Windows. Per la prossima esecuzione usare una cartella di esito nuova. I pacchetti della prima anteprima rimangono separati.

bb9ceec, candidate5. La prima esecuzione completa ha fermato la preparazione degli archivi. La freccia di scorrimento in Acquisizione superava il pannello di 12 DIP a 560 DIP in otto lingue. Risultato UI 668/676. Eliminato il margine esterno negativo conservando lo spazio riservato ai comandi di scorrimento. Rivedendo la ricerca alla larghezza minima è stato possibile mantenere insieme data e ora. Verificate le schermate aggiornate e ripetuti i casi mirati, senza modificare le tolleranze.

cfda90f, candidate6. Superati 1.327 test e verificati sei archivi, con 142 copie di moduli. Ripetuto il percorso su Windows x64, dalla ricerca alle 21 all’anteprima del singolo incidente. Su 96 salti con 800 incidenti, 76 hanno richiesto al massimo 16,7 ms. La mediana di selezione e la memoria residente sono aumentate. La galleria locale conserva 81 immagini. La seconda anteprima rimane disponibile separatamente in `artifacts/v1/Prova2`.

## Terza anteprima

e7ae83f, candidate7. Il nuovo confronto riunisce i dati già presenti nei due episodi. In Windows la versione di RenderBench è la stessa nell’esempio delle 21.14 e cambia in una seconda variante. A ogni campo corrisponde un esito leggibile anche senza colore. Il confronto non altera i gruppi, la cronologia o il contenuto dell’esportazione del singolo incidente. Nella stessa sessione di prova la Panoramica distribuisce tre eventi su tre giorni locali. Salute ne conta uno e due in due intervalli da 21 ore. Le altre sei barre sono vuote. I due totali coincidono.

La lista utilizza lo spazio rimanente sotto i filtri. In una prima variante a due colonne, con 800 incidenti e 72 salti, la mediana era 19,22 ms. Dopo la correzione della misura dell’area visibile, quattro esecuzioni separate da 24 salti hanno dato una mediana di 13,57 ms e un 95° percentile di 26,14 ms. La selezione richiede più tempo rispetto alle due versioni precedenti. Il collaudo grafico non misura i fotogrammi mostrati dal monitor.

Superati 1.349 test selezionati su Windows x64, compresi 698 test dell’interfaccia. Tre prove che richiedono dati reali erano escluse a monte. Controllate copie delle cronologie di entrambe le versioni precedenti. La reimportazione ha aggiornato soltanto la data di salvataggio attesa. La galleria locale include 93 immagini e due sequenze. Il video di 32,6 secondi è rallentato e contiene pause di lettura.

Controllando in Windows la variante con cambio di versione ho trovato due indicazioni diverse sullo stesso episodio. L’elenco mostrava la priorità di contesto. Nel dettaglio compariva in rosso la classificazione tecnica del rilievo. La revisione successiva conserva la priorità della riga anche nel titolo del dettaglio. La gravità registrata, la forza delle evidenze e le firme rimangono invariate.

## Quarta anteprima

17 dicembre 2026 · eef796a · candidate8

Il riepilogo, l’elenco e il titolo del dettaglio usano gli stessi tre livelli di priorità. Ho provato la correzione con due copie del pacchetto estratto su Windows 11 x64. A 1280 × 800 ho aperto dalla Panoramica un evento di contesto. Il confronto ha evidenziato il passaggio da 1.0.0.0 a 1.1.0.0 e tre campi invariati, mantenendo la priorità e distinguendo la differenza osservata dalla causa ancora incerta. A 560 × 600 ho cercato nel report la chiusura improvvisa delle 21.14, confrontato gli episodi, ripreso il risultato con Esc, riaperto il dettaglio con Invio e controllato l’anteprima del solo incidente selezionato.

Superati 1.350 test selezionati su 1.350, di cui 699 sull’interfaccia. Escluse tre prove su dati reali. Ho verificato sei archivi, 142 copie di moduli e la riapertura di copie delle cronologie sintetiche delle tre anteprime precedenti. In ciascuna sono rimaste due analisi e cinque incidenti. Con 800 incidenti sintetici, 83 salti su 96 hanno richiesto al massimo 16,7 ms. La mediana è 13,54 ms e il 95° percentile è 24,37 ms. Selezione, annullamento e memoria richiedono ancora attenzione rispetto alla prima anteprima.

La prova locale parte da `artifacts/v1/Prova4/Apri-demo.cmd`. La variante con due versioni si apre con `Apri-versioni.cmd`. In `artifacts/v1/CONSEGNA4.md` si trovano i pacchetti, la galleria con 93 immagini, il filmato rallentato e il PDF. I dati dei due esempi sono sintetici.

Per la prossima verifica partire dai file distribuiti e dalla [matrice delle piattaforme](PLATFORMS.md). Usare sistemi puliti, campioni autorizzati per WER e dump, lettori di schermo e misure dei tempi su monitor fisici. Le prove locali documentate in [VALIDATION.md](VALIDATION.md) riguardano il PC di sviluppo. Le altre cinque architetture e piattaforme hanno superato la verifica dei pacchetti. Rimangono da provare sui rispettivi sistemi.
