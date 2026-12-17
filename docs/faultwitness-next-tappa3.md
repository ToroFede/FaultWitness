# Ripresa FaultWitness Next — Tappa 3

- Riparti dal checkpoint della Tappa 2 sul ramo di sviluppo locale, successore di `3607e98`. Il checkpoint contiene questa nota.
- La ricerca guidata è in Analizza, nel percorso per orario. Ordina fino a 12 suggerimenti per distanza dall’orario con motivazione, copertura e accesso al dettaglio. Un timestamp basato soltanto sulla scrittura di un file non basta per suggerire un incidente.
- `DiagnosticFacts` conserva il limite di 30 secondi per le identità esplicite e quello di 2 secondi per il riscontro di firma tra fonti. Identità discordanti, istanze di processo diverse e più riscontri plausibili impediscono l’abbinamento. `IsAmbiguousCrashMirror` segnala i rapporti contesi senza contarli come ulteriori crash. Il contesto grafico esclude i record informativi del produttore.
- I dump applicativi rilevati per nome e tempo sono candidati. Un PID nel nome restringe la ricerca quando il PID dell’incidente è disponibile. Il conteggio e il prossimo controllo sono in `IncidentDiagnosticSummary`, condivisa da dettaglio, Markdown e HTML. Il JSON conserva il suo contratto.

## Verifiche della Tappa 2

- Suite complete, eseguite in sequenza con .NET SDK 10.0.404. Core 29/29, Rules 293/293, Windows 172/172, Export 11/11.
- UI dopo le correzioni. 101/101 nella selezione `GuidedIncidentSearchTests|CommandFeedbackTests|CorePagesAxamlTests|Localization` sui nomi completi dei test. Le altre verifiche UI risalenti alla prima esecuzione completa precedono le correzioni. Il test `GuidedIncidentSearchTests` genera due screenshot della UI reale con dati sintetici se è impostata la variabile `FAULTWITNESS_GUIDED_SCREENSHOT` con il percorso di un PNG.

## Prossimo intervento

Partire dal rilevamento esistente in `WindowsDiagnosticsProvider` e dalla correlazione in `ProviderAwareRule`. Progettare un risultato locale per artefatto con formato, provenienza, esito, limiti e annullamento. Verificare metadati, eccezione e moduli disponibili su minidump sintetici. Tenere distinti i formati applicativi e kernel. Testare l’associazione prima di presentare i dati del dump come prove dell’incidente. I candidati ambigui richiedono un riscontro aggiuntivo prima dell’associazione. Conservare l’analisi in sola lettura e gli export privi di contenuto del dump.
