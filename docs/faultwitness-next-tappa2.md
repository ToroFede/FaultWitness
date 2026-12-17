# Ripresa FaultWitness Next — Tappa 2

- Riparti dal checkpoint locale della Tappa 1 (`3607e98`); baseline pubblicata `main` beta.3: `d57d0a4`.
- La Tappa 1 arricchisce dettaglio incidente e Markdown con `IncidentDiagnosticSummary`, riusato da UI ed Export; JSON mantiene lo schema esistente. Fixture sintetica: `fixtures/scenarios/application_crash_detail.json`.
- Verifiche Tappa 1: Export 11/11; regressioni UI mirate su dettaglio, localizzazione e presentazione 115/115; fixture renderizzata nello screenshot `faultwitness-stage1-incident.png`.
- Limite noto: il significato dei codici eccezione è descritto solo per quattro codici Windows riconosciuti; gli altri restano esplicitamente non interpretati. Nessuna lettura di dump introdotta.

## Prossimo intervento

Segui la Tappa 2 di `Piano-FaultWitness-Next.md`: nella ricerca attuale aggiungi sintomo e applicazione facoltativa; verifica selezione e deduplica fra Event 1000, WER 1001, `Report.wer` e Reliability. Preferisci ID verificabili, poi identità, firma e finestra temporale motivata. Mantieni distinti due crash ravvicinati della stessa app; un dump ambiguo resta un candidato. Estendi le fixture sintetiche per coprire questi casi e verifica che la provenienza resti visibile.

Non ripetere l’audit generale. Mantieni la Tappa 2 isolata in un nuovo checkpoint locale e fermati prima della Tappa 3.
