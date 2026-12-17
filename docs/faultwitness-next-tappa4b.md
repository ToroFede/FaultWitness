# FaultWitness Next — Tappa 4B

Stato: implementazione locale completata; nessuna pubblicazione. Il checkpoint parte dal design Unified approvato (`0b6772a`) e dal checkpoint del design system/shell (`a301b48`). Il pacchetto beta.4 non è stato modificato.

## Implementato

- Palette Light/Dark con accento petrolio, token condivisi, gerarchia e stato selezionato per la navigazione laterale; la navigazione si compatta alle larghezze ridotte.
- Home Essenziale e Avanzata alimentate dall'ultimo risultato disponibile. Il cambio di modalità è solo di presentazione; intervallo, filtri e selezione sono mantenuti compatibilmente. L'analisi può avviarsi direttamente per 24 ore, 7, 30 o 90 giorni.
- Filtri per categoria/priorità, distribuzione di gravità, conteggi distinti e grafico temporale selezionabile. Il grafico espone intervalli coperti, parziali o non esaminati; un valore zero non viene presentato come prova di copertura completa. La tabella espandibile fornisce un'alternativa accessibile.
- Nuova pagina Salute con raggruppamento per pattern diagnostico esistente e, per i record residui, famiglia di categoria. I singoli incidenti restano separati; il raggruppamento non afferma una causa comune. Elenco virtualizzato, selezione sincronizzata, timeline, provenienza, copertura, limiti e prossimo controllo.
- Ritorno dal dettaglio conserva la pagina di provenienza. La nuova presentazione usa le otto lingue già supportate. Capture, Restore, ricerca guidata, dettaglio, importazione e altre pagine restano instradati attraverso i servizi e i modelli esistenti.
- Il riepilogo non inventa un intervallo quando il risultato non ne contiene uno. Le famiglie diagnostiche riutilizzano pattern e incidenti esistenti; nessuna regola, correlazione o raccolta è stata modificata.
- La build di sviluppo accetta `FAULTWITNESS_DATA_DIRECTORY` per un profilo separato, così l'avvio manuale non scrive nelle impostazioni/storico beta.4.

## Verifica

- Suite completa `FaultWitness.UI.Tests` (`dotnet test tests/FaultWitness.UI.Tests/FaultWitness.UI.Tests.csproj --no-restore`): **592/592 superati**, 0 falliti, 0 ignorati (2m 7s).
- I rendering sono prodotti dall'app Avalonia effettiva in modalità headless, con fixture sintetiche generalizzabili e nessun dato diagnostico personale. Sono incluse Home Essenziale/Avanzata e Salute in Light/Dark, grafico selezionato, molti record (800) e finestra stretta (560 px).
- Le prove automatizzate coprono i testi e i binding nelle otto lingue, cambio modalità/intervallo senza nuova raccolta, filtri, selezione, provenienza/copertura, ritorno al contesto, temi e viewport ridotta.
- Confronto con i prototipi Unified: sono mantenute navigazione laterale, gerarchia essenziale/avanzata, superficie temporale selezionabile e master/detail di Salute. I rendering mostrano risultati e copertura reali del modello; non replicano i valori del prototipo. La vista stretta impila il pannello contestuale sotto l'elenco.
- Narrator e DPI fisici non sono stati verificati manualmente. Nessuna analisi dei log personali del PC è stata eseguita.

## Avvio locale isolato

Da PowerShell nella radice del repository:

```powershell
$env:FAULTWITNESS_DATA_DIRECTORY = Join-Path $env:TEMP 'FaultWitness-Stage4B-profile'
dotnet run --no-restore --project .\src\FaultWitness.App\FaultWitness.App.csproj
Remove-Item Env:FAULTWITNESS_DATA_DIRECTORY
```

È la build Debug dal repository, separata dal pacchetto beta.4. L'app usa il profilo indicato per impostazioni e cronologia; le fonti diagnostiche di Windows vengono lette solo quando viene avviata un'analisi. Per provare schermate e comandi senza raccogliere evidenze reali, aprire Home/Salute e non avviare l'analisi.

## Controlli manuali ancora aperti

Con Narrator attivo (`Ctrl+Win+Enter`): percorrere con Tab la navigazione e i comandi Home; verificare nome e stato selezionato di modalità/intervallo; selezionare un bucket e controllare annuncio di intervallo, conteggio, copertura e tabella alternativa; in Salute selezionare un gruppo e verificare annuncio di stato, conteggio, selezione e accesso alle occorrenze. Se si esegue un'analisi reale, controllare annunci di avvio, annullamento, completamento ed errore. La verifica con Narrator rimane aperta finché non viene ascoltata manualmente.

## Ripresa Tappa 4C

Partire dal checkpoint finale 4B. Applicare la convergenza visiva approvata soltanto a dettaglio incidente e ricerca guidata, usando i prototipi Unified e le presentazioni/contratti diagnostici esistenti. Conservare fatti, interpretazioni e limiti distinti; non ripetere la progettazione e non riaprire la beta.4. I controlli residui beta.4 restano separati dalla Tappa 4B.
