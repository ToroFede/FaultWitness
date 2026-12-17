# Try FaultWitness with invented incidents

Extract the examples and the Windows package into separate folders. Start FaultWitness and use **Ctrl+O** to open one JSON file at a time. If you have enabled history, imported cases can appear there. No system scan is required. Times are shown in your time zone.

1. **01-renderbench.json** contains two separate application crashes several days apart. Each has multiple records. Open a crash and compare the two episodes. Compare the module, error code and version. Multiple reports of one failure do not make a cause more likely.
2. **02-callback.json** uses the same process and module name across two different error codes. Check which episode has the callback exception. The name alone cannot tell you what the person was doing when it crashed.

Try copying a minimal summary. Check whether a support person could understand the conclusion. Save the detailed report only if you need to inspect individual records privately. Imported examples cannot start a local investigation on your computer.

## Prova in italiano

Estrai separatamente l’app e gli esempi. Avvia FaultWitness e usa **Ctrl+O** per aprire un file JSON alla volta. Se la cronologia è attiva, gli esempi possono comparire tra le analisi salvate. Gli orari sono locali.

- **01-renderbench.json** contiene due arresti a distanza di giorni. Apri un episodio e confronta versione, modulo e codice. Le segnalazioni multiple di uno stesso arresto si riferiscono a un unico episodio.
- **02-callback.json** contiene due codici di errore differenti a parità di nome del programma e del modulo. Individua il caso con l’eccezione durante una callback. Il nome del programma da solo non rivela l’attività in corso.

Prova a copiare il riepilogo minimo e valuta se la conclusione ti è utile. Il rapporto dettagliato serve per consultare i singoli dati in privato. Questi esempi importati non avviano una verifica locale sul tuo computer.
