# FW-4CF-01-R1 — correzioni visuali di Salute

- Data: 20 novembre 2026
- Ramo di sviluppo locale
- HEAD iniziale: `3265cbd44edf81c21d1e396be336a3482f6d9d21`
- Stato: checkpoint R1 completato e salvato in un commit locale.

## Correzioni

Intestazioni e campi delle righe condividono ora la stessa griglia utile; il test misura posizione e larghezza dei controlli reali a 1440 e 1280 px, compresa la larghezza occupata dalla scrollbar. In compatto i dettagli occupano tutta la riga disponibile: il rendering tedesco a 560 px mostrava prima testo impilato in una colonna stretta. Il conteggio delle famiglie resta visibile nella testata compatta. La disclosure misura 36×36 px, ha nome accessibile e non occupa più tutta l'altezza della riga. La selezione e l'espansione restano distinte.

Ho riprodotto il blocco della selezione dopo un'interazione interrotta: il focus lasciava attivo il flag che separa espansione e selezione. Il reset è collegato a perdita di focus, perdita di cattura e rilascio dei tasti di attivazione; la regressione ora verifica che la selezione da tastiera successiva funzioni. La scritta sull'elenco virtualizzato è stata rimossa, mantenendo la virtualizzazione. L'ispettore non ripete fatti e limiti già mostrati nell'espansione e la copertura fonti scompare quando non esistono righe di copertura.

## Rendering e confronto

Le catture Avalonia, con soli dati sintetici, sono in `artifacts/stage4c-final/rendered/fw-4cf-01-r1/`:

- `health-it-Light-1440x900.png` e `health-it-Dark-1440x900.png` — fixture con riga espansa e ispettore.
- `health-it-Light-1280x800.png` — fixture e riga espansa.
- `health-many-de-Light-560x900.png` — lingua tedesca e 800 incidenti sintetici; la famiglia selezionata comprende 798 occorrenze e il controllo ne realizza solo una parte visibile.
- `health-no-analysis-it-Light-1440x900.png` — senza analisi né sezione vuota “Fonti esaminate”.
- `health-it-Light-900x1000.png` — layout compatto con ispettore impilato.
- `compare-unified-vs-fw-1440x900-light.png` e `compare-unified-vs-fw-1440x900-dark.png` — tavole Unified e catture FaultWitness affiancate alle stesse dimensioni.

Nel confronto wide entrambe le viste mettono gruppi a sinistra e inspector a destra. FaultWitness conserva le colonne separate per stato, gravità, conteggio, ultima occorrenza e ricorrenza; la griglia ora coincide a pixel tra intestazioni e righe. La tavola Unified contiene anche una riga dimostrativa senza incidenti (“Dispositivi e driver”); FaultWitness mostra le sole due famiglie prodotte dai 3 incidenti sintetici e 8 record del fixture, senza inventarne una terza. Unified dispone copertura fonti e andamento complessivo in superfici dedicate; R1 mantiene la copertura esistente in un pannello sotto i gruppi. La timeline proporzionale, il grafico complessivo e la copertura temporale restano nel blocco FW-4CF-02.

## Verifica

- Build del progetto UI test con MSBuild 18.6 (SDK .NET 10.0.303): riuscita, 0 avvisi, 0 errori.
- `Stage4CFinalVisualTests`: **8/8 superati**, 0 ignorati. Copre geometria delle colonne, scrollbar interna, ridimensionamento in compatto, disclosure accessibile, gesto interrotto, assenza di analisi e rendering.
- Rendering locale: **1/1 superato**, con 8 lingue e 3 temi; chiavi di localizzazione: **8/8 superate**. Totale dei test mirati distinti: **17/17**.
- Rendering Light, Dark, 1280×800, 560×900 tedesco e assenza di analisi controllati visivamente a risoluzione piena; confronti Light e Dark rivisti.
- La suite completa non è stata rilanciata. Narrator, display fisico e DPI fisici non verificati.
- La CLI `dotnet build/test` non ha superato l'inizializzazione del workload nel profilo gestito (accesso negato al Service Control Manager); build e test sono stati eseguiti avviando MSBuild direttamente e disabilitando il workload resolver.

Non sono state modificate le fonti diagnostiche, il pacchetto beta.4 o l'host Windows. Nessun lavoro FW-4CF-02 è iniziato.
