# FaultWitness Next — Tappa 4C, checkpoint parziale

## Stato

La revisione 4B e la convergenza 4C sono **parzialmente implementate**. Non dichiarare la Tappa 4 conclusa: i grafici, Salute e il dettaglio sono ancora visivamente e funzionalmente distanti dalle tavole Unified approvate. Non sono state apportate modifiche a collector, regole, correlazioni, parser dei dump, database o export. Nessuna release o modifica al pacchetto beta.4.

Checkpoint locali: `5bc6e1e` (Home e grafico), `e825cf3` (Salute e gravità), `4c9a7d3` (dettaglio a colonne), `fd820a1` (ricerca guidata); le rifiniture e questo documento sono nel commit successivo. Sviluppo locale, baseline `b9bec45` conservata.

## Revisione e modifiche realizzate

- La 4B disponeva Home prevalentemente in verticale con tre metriche grandi, grafico spezzato e date complete ripetute; rispetto a Unified il prossimo passo era poco in evidenza. Ora Home dispone riepilogo/grafico e pannello contestuale in due colonne adattive; in Essenziale compaiono righe compatte ordinate per priorità esistente, con il contesto generale accessibile. In Avanzata i controlli di conteggio sono più compatti. Intervallo, selezione e percorsi esistenti restano gestiti dal modello della 4B.
- Il grafico usa otto colonne in una griglia che non va a capo nella vista desktop, etichette sintetiche localizzate e una disposizione che evita la sovrapposizione tra barra e testo. I nomi accessibili e la tabella alternativa conservano gli intervalli completi e la copertura. I conteggi continuano a derivare da incidenti distinti, non da record; nessuna modifica a raccolta o correlazione.
- In Salute l'elenco rimane virtualizzato ma non riserva più sempre 520 px quando contiene poche righe. I bucket temporali hanno punti su una linea anziché barre piene. L'elenco delle occorrenze nell'ispettore è virtualizzato e limitato in altezza. La massima gravità registrata è distinta dallo stato/copertura, localizzata nelle otto lingue e inclusa nel nome accessibile; un test copre copertura parziale e gravità alta.
- Il dettaglio conserva tutti i controlli e le proiezioni esistenti, incluso il dump su richiesta e annullabile. Le sezioni scorrono in due colonne indipendenti quando c'è spazio e in una colonna nell'ordine originario quando la finestra è stretta. Un difetto iniziale che lasciava vuota la colonna contestuale è stato corretto invalidando la disposizione dopo l'assegnazione delle colonne.
- La pagina Analizza dispone campi e spiegazioni in colonne adattive, mantenendo sintomo, applicazione, data, ora, finestra, risultati e comandi esistenti; elimina una ripetizione della spiegazione.
- Il test visuale 4B scrive ora in `artifacts/stage4c/rendered/suite`, per non sovrascrivere più i precedenti rendering. Durante la prima suite il test aveva sovrascritto le immagini 4B: sono state **rigenerate dal checkpoint `b9bec45` in un worktree temporaneo**, quindi i file attuali sono riproduzioni della baseline, non gli stessi file originali. Il worktree Git è stato rimosso; una directory temporanea vuota può essere rimasta a causa di un errore di permesso durante la rimozione.

## Verifiche e rendering

- Suite completa `FaultWitness.UI.Tests`: prima esecuzione 591/594, con tre regressioni sulla lista Home; dopo la correzione **594/594 superati**, 0 ignorati. Test mirati successivi per i rendering sintetici e il dump confermato: 1/1 ciascuno. I test di layout precedenti sono stati adattati dove verificavano la vecchia modalità o dimensioni, mantenendo le verifiche di visibilità, focus e superficie.
- `artifacts/stage4c/rendered/`: render Avalonia effettivi con fixture sintetiche, Home Essenziale/Avanzata e Salute a 1440×900 in italiano/inglese e Light/Dark; Home a 1280×800; Salute a 560×900 con 800 incidenti e tedesco; Home senza analisi e con zero incidenti; ricerca guidata; dettaglio con candidato condiviso e dettaglio con dump confermato. I rendering non usano dati diagnostici personali.
- `compare-home-essential.png`, `compare-home-advanced.png`, `compare-health.png` affiancano Unified, 4B rigenerata e nuova app. Lingue, dimensioni e fixture del prototipo e dell'app non sono identiche: il confronto è visivo, non una comparazione dei valori. Non è disponibile un rendering 4B originale di dettaglio/ricerca nella matrice indicata, quindi non viene presentato un falso confronto a tre per quelle pagine.
- Accessibilità verificata solo tramite i test automatici esistenti e mirati; **Narrator e DPI fisici non sono stati verificati manualmente**. Non sono stati generati screenshot per ogni combinazione richiesta: copertura completa e parziale sono trattate nei test, ma non esiste qui una matrice grafica completa delle due condizioni; la traduzione lunga visualizzata è il tedesco nella vista stretta. Non è stata effettuata un'ispezione estetica approfondita di ogni pagina secondaria.

## Differenze ancora aperte rispetto a Unified

1. Home Avanzata mostra ancora incidenti individuali nella sezione inferiore, non la tabella di gruppi del prototipo; fonti/coper­tura sono ancora sotto il grafico e non nell'intero pannello destro. L'essenziale resta più alta e più piena di controlli del riferimento; va affinata la priorità visuale e va resa più immediata la sintesi della copertura.
2. Salute non ha ancora le righe espandibili strutturate in colonne né il grafico complessivo approvato. La timeline raggruppa gli incidenti in bucket, non rappresenta un marcatore per singolo evento; non presentarla come tale. Il pannello contestuale conserva le funzioni ma richiede rifinitura e una verifica sistematica di grandissimi gruppi e accessibilità.
3. Il grafico Home è ancora composto da controlli interattivi e celle di copertura, non raggiunge la qualità grafica e la proporzione del prototipo. Mancano una visualizzazione scalabile della distribuzione di gravità, una gestione grafica più ricca delle sovrapposizioni e un confronto completo tra intervallo originario e intervallo visualizzato. La tabella accessibile deve essere preservata.
4. Il dettaglio a due colonne conserva la logica e i dump ma non è ancora una fedele ricostruzione Unified: gerarchia, superfici, densità e riepilogo dei metadati necessitano lavoro. La ricerca guidata conserva il flusso ma richiede rifinitura e confronto grafico ulteriore.
5. Non è stata completata un'uniformazione sistematica delle altre pagine, né una verifica manuale complessiva di tastiera, Narrator, DPI e tutte le combinazioni di lingue e temi. Per questo il risultato è un checkpoint funzionante, non la chiusura della Tappa 4.

## Avvio locale con profilo isolato

Da PowerShell nella radice del repository:

```powershell
$env:FAULTWITNESS_DATA_DIRECTORY = Join-Path $env:TEMP 'FaultWitness-Stage4C-profile'
dotnet run --no-restore --project .\src\FaultWitness.App\FaultWitness.App.csproj
Remove-Item Env:FAULTWITNESS_DATA_DIRECTORY
```

Il profilo separa impostazioni e cronologia dal pacchetto beta.4. Una vera analisi, se avviata dall'utente, legge le fonti diagnostiche del PC; i rendering citati qui sono stati ottenuti esclusivamente con fixture sintetiche.
