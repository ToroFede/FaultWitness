using System.Globalization;
using FaultWitness.Platform.Disk;

namespace FaultWitness.App.Presentation;

public sealed class DiskPresentation(CultureInfo culture)
{
    private readonly int column = culture.TwoLetterISOLanguageName switch
    {
        "it" => 1, "es" => 2, "fr" => 3, "de" => 4, "pt" => 5, "ru" => 6, "pl" => 7, _ => 0
    };

    public CultureInfo Culture { get; } = culture;
    public string this[string key] => Labels[key][column];

    public string Explanation => string.Format(Culture, this["Limits"], StorageSurvey.EntryLimit);

    public string Size(long bytes)
    {
        var index = 0;
        double value = bytes;
        while (value >= 1024 && index < Units.Length - 1) { value /= 1024; index++; }
        return value.ToString(index == 0 ? "N0" : "N2", Culture) + " " + Units[index];
    }

    public string Sizes(long logical, long allocated) => $"{this["Logical"]} {Size(logical)}   ·   {this["Allocated"]} {Size(allocated)}";

    public string Counts(SurveyProgress count) => string.Join("   ·   ",
        Count("Files", count.Files), Count("Excluded", count.Excluded), Count("Skipped", count.Skipped), Count("Duplicates", count.Duplicates));

    public string Count(string key, int number) => this[key] + " " + number.ToString("N0", Culture);

    public IEnumerable<ProfileRow> ProfileRows(IReadOnlyList<ProfileSize> sizes)
    {
        foreach (var category in Enum.GetValues<ProfileCategory>())
        {
            var name = this[category.ToString()];
            var row = sizes.FirstOrDefault(item => item.Category == category);
            var count = row?.Count.ToString("N0", Culture) ?? "—";
            var logical = row is null ? "—" : Size(row.Logical);
            var allocated = row is null ? "—" : Size(row.Allocated);
            yield return new(name, count, logical, allocated, row is null ? $"{name} · {this["Partial"]}" :
                $"{name} · {Count("Files", row.Count)} · {Sizes(row.Logical, row.Allocated)}");
        }
    }

    public IEnumerable<DiskGroup> Groups(SurveyResult survey) =>
        survey.Items.GroupBy(i => i.Group).OrderByDescending(group => group.Sum(i => i.Logical))
            .Select(group => new DiskGroup($"{this[group.Key.ToString()]}   ·   {Count("Files", group.Count())}",
                Sizes(group.Sum(i => i.Logical), group.Sum(i => i.Allocated)),
                group.Sum(i => i.Logical) * 100d / Math.Max(1L, survey.Totals.Logical),
                group.OrderByDescending(i => i.Logical).Select(i => new DiskRow(DisplayPath(i.RelativePath), Sizes(i.Logical, i.Allocated))).ToList()));

    public static string DisplayPath(string path) => new(path.Select(c =>
        char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? '�' : c).ToArray());

    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
    private static readonly Dictionary<string, string[]> Labels = new(StringComparer.Ordinal)
    {
        ["Category"] = ["Category", "Categoria", "Categoría", "Catégorie", "Kategorie", "Categoria", "Категория", "Kategoria"],
        ["HistoryDatabase"] = ["History database", "Database cronologia", "Base del historial", "Base de l’historique", "Verlaufsdatenbank", "Base do histórico", "База истории", "Baza historii"],
        ["HistoryWal"] = ["Write-ahead log (WAL)", "Registro di scrittura (WAL)", "Registro de escritura (WAL)", "Journal d’écriture (WAL)", "Schreibprotokoll (WAL)", "Registo de escrita (WAL)", "Журнал записи (WAL)", "Dziennik zapisu (WAL)"],
        ["ActiveSettings"] = ["Active settings", "Impostazioni attive", "Ajustes activos", "Paramètres actifs", "Aktive Einstellungen", "Definições ativas", "Текущие настройки", "Aktywne ustawienia"],
        ["RecentCopies"] = ["Temporary copies · under 7 days", "Copie temporanee · meno di 7 giorni", "Copias temporales · menos de 7 días", "Copies temporaires · moins de 7 jours", "Temporäre Kopien · unter 7 Tagen", "Cópias temporárias · menos de 7 dias", "Временные копии · менее 7 дней", "Kopie tymczasowe · poniżej 7 dni"],
        ["OlderCopies"] = ["Temporary copies · 7 days or more", "Copie temporanee · almeno 7 giorni", "Copias temporales · 7 días o más", "Copies temporaires · 7 jours ou plus", "Temporäre Kopien · ab 7 Tagen", "Cópias temporárias · 7 dias ou mais", "Временные копии · от 7 дней", "Kopie tymczasowe · od 7 dni"],
        ["ParkedCopies"] = ["Parked copies", "Copie accantonate", "Copias apartadas", "Copies mises de côté", "Zurückgelegte Kopien", "Cópias separadas", "Отложенные копии", "Odłożone kopie"],
        ["RecoveryJournal"] = ["Maintenance recovery journal", "Registro di ripristino manutenzione", "Registro de recuperación de mantenimiento", "Journal de récupération de maintenance", "Wiederherstellungsprotokoll der Wartung", "Registo de recuperação da manutenção", "Журнал восстановления обслуживания", "Dziennik przywracania konserwacji"],
        ["AllocationNote"] = ["Allocated blocks may be shared. These sizes do not predict how much space you could free.", "I blocchi allocati possono essere condivisi. Le dimensioni indicate non stimano lo spazio liberabile.", "Los bloques asignados pueden compartirse. Estos tamaños no indican cuánto espacio se puede liberar.", "Les blocs alloués peuvent être partagés. Ces tailles ne prédisent pas l’espace récupérable.", "Zugewiesene Blöcke können gemeinsam genutzt werden. Die Größen geben keinen Aufschluss über freisetzbaren Speicherplatz.", "Os blocos alocados podem ser partilhados. Os tamanhos não indicam o espaço que pode libertar.", "Выделенные блоки могут быть общими. Размеры не показывают, сколько места можно освободить.", "Przydzielone bloki mogą być współdzielone. Rozmiary nie wskazują, ile miejsca można zwolnić."],
        ["RecoveryNote"] = ["Keep the parked copy and journal together for recovery. Active settings and recent copies are protected.", "Conserva insieme la copia accantonata e il registro per il ripristino. Le impostazioni attive e le copie recenti sono protette.", "Conserva la copia apartada y el registro juntos para restaurarla. Los ajustes activos y las copias recientes están protegidos.", "Gardez la copie mise de côté et le journal ensemble pour la restauration. Les paramètres actifs et copies récentes sont protégés.", "Kopie und Protokoll zur Wiederherstellung zusammen aufbewahren. Aktive Einstellungen und neuere Kopien sind geschützt.", "Guarde a cópia separada e o registo juntos para o restauro. As definições ativas e as cópias recentes estão protegidas.", "Для восстановления храните отложенную копию вместе с журналом. Текущие настройки и свежие копии защищены.", "Na potrzeby odzyskiwania zachowaj odłożoną kopię wraz z dziennikiem. Aktywne ustawienia i najnowsze kopie są chronione."],
        ["StorageStart"] = ["What takes up space?", "Cosa occupa spazio?", "¿Qué ocupa espacio?", "Qu’est-ce qui prend de la place ?", "Was belegt Speicherplatz?", "O que ocupa espaço?", "Что занимает место?", "Co zajmuje miejsce?"],
        ["Capacity"] = ["Local drives", "Unità locali", "Unidades locales", "Volumes locaux", "Lokale Laufwerke", "Unidades locais", "Локальные диски", "Dyski lokalne"],
        ["CapacityHelp"] = ["Check free space without scanning files.", "Controlla lo spazio disponibile senza esaminare i file.", "Consulta el espacio libre sin analizar archivos.", "Vérifiez l’espace libre sans analyser les fichiers.", "Freien Speicherplatz ohne Dateiscan prüfen.", "Consulte o espaço livre sem analisar ficheiros.", "Проверьте свободное место без анализа файлов.", "Sprawdź wolne miejsce bez skanowania plików."],
        ["StorageLimits"] = ["What the totals include", "Come leggere i totali", "Cómo interpretar los totales", "Comprendre les totaux", "Summen richtig lesen", "Como interpretar os totais", "Как читать итоги", "Jak interpretować sumy"],
        ["Footprint"] = ["FaultWitness data on this device", "Dati di FaultWitness sul dispositivo", "Datos de FaultWitness en el dispositivo", "Données locales de FaultWitness", "Lokale Daten von FaultWitness", "Dados locais do FaultWitness", "Локальные данные FaultWitness", "Lokalne dane FaultWitness"],
        ["HistorySpace"] = ["History database and write-ahead log", "Database della cronologia e registro di scrittura", "Base de datos del historial y registro de escritura", "Base de l’historique et journal d’écriture", "Verlaufsdatenbank und Schreibprotokoll", "Base de dados do histórico e registo de escrita", "База истории и журнал записи", "Baza historii i dziennik zapisu"],
        ["OldFiles"] = ["Temporary settings files older than 7 days", "File temporanei delle impostazioni da oltre 7 giorni", "Archivos de ajustes temporales de más de 7 días", "Fichiers temporaires de réglages de plus de 7 jours", "Temporäre Einstellungsdateien älter als 7 Tage", "Ficheiros temporários de definições com mais de 7 dias", "Временные файлы настроек старше 7 дней", "Pliki tymczasowe ustawień starsze niż 7 dni"],
        ["Protected"] = ["This check leaves all files unchanged. Manage history retention in Settings.", "La verifica lascia intatti tutti i file. Puoi scegliere la durata della cronologia nelle Impostazioni.", "La revisión deja todos los archivos intactos. Configura la conservación del historial en Ajustes.", "La vérification préserve tous les fichiers. Réglez la durée de conservation de l’historique dans Paramètres.", "Die Prüfung lässt alle Dateien unverändert. Die Aufbewahrungszeit des Verlaufs lässt sich in den Einstellungen festlegen.", "A verificação mantém todos os ficheiros intactos. Defina o período de conservação do histórico nas Definições.", "При проверке файлы остаются без изменений. Срок хранения истории можно выбрать в настройках.", "Sprawdzanie pozostawia pliki bez zmian. Czas przechowywania historii wybierzesz w ustawieniach."],
        ["ProtectHelp"] = ["Personal files, system logs and crash reports are excluded.", "File personali, registri di sistema e report di arresto restano esclusi.", "Se excluyen archivos personales, registros del sistema e informes de errores.", "Fichiers personnels, journaux système et rapports de plantage exclus.", "Persönliche Dateien, Systemprotokolle und Absturzberichte bleiben ausgeschlossen.", "Ficheiros pessoais, registos do sistema e relatórios de falha ficam excluídos.", "Личные файлы, системные журналы и отчёты о сбоях исключены.", "Pliki osobiste, dzienniki systemu i raporty awarii są wykluczone."],
        ["Check"] = ["Review local data", "Esamina dati locali", "Revisar datos locales", "Examiner les données locales", "Lokale Daten prüfen", "Ver dados locais", "Проверить локальные данные", "Sprawdź dane lokalne"],
        ["MoveHelp"] = ["Review and confirm each move. Check again to restore a parked copy. No disk space is freed.", "Verifica e conferma ogni spostamento. Ripeti il controllo per ripristinare la copia. Lo spazio libero resta invariato.", "Revisa y confirma cada traslado. Vuelve a revisar para restaurar la copia. No se libera espacio.", "Vérifiez et confirmez chaque déplacement. Relancez le contrôle pour restaurer la copie. Aucun espace libéré.", "Jede Verschiebung prüfen und bestätigen. Zur Wiederherstellung erneut prüfen. Kein Speicherplatz wird frei.", "Confirme cada movimento. Volte a verificar para restaurar a cópia. Não liberta espaço.", "Подтвердите каждое перемещение. Для восстановления повторите проверку. Место на диске не освобождается.", "Potwierdź każde przeniesienie. Sprawdź ponownie, aby przywrócić kopię. Miejsce na dysku nie jest zwalniane."],
        ["Limits"] = [
            "Up to {0:N0} entries. Logical size counts file bytes. Allocated size counts disk blocks, which can be shared.",
            "Fino a {0:N0} elementi. La dimensione logica conta i byte dei file. Quella allocata conta i blocchi su disco, anche condivisi.",
            "Hasta {0:N0} elementos. El tamaño lógico cuenta bytes de archivo. El asignado cuenta bloques de disco, incluso compartidos.",
            "Jusqu’à {0:N0} éléments. La taille logique compte les octets des fichiers. La taille allouée compte les blocs, même partagés.",
            "Bis zu {0:N0} Einträge. Logisch zählt die Bytes der Dateien. Belegt zählt die Blöcke, auch gemeinsam genutzte.",
            "Até {0:N0} itens. O tamanho lógico conta os bytes dos ficheiros. O alocado conta os blocos de disco, mesmo partilhados.",
            "До {0:N0} элементов. Логический размер учитывает байты файлов, выделенный — блоки диска, включая общие.",
            "Do {0:N0} wpisów. Rozmiar logiczny liczy bajty plików. Przydzielony rozmiar liczy bloki dysku, również współdzielone."
        ],
        ["Storage"] = ["Storage", "Archiviazione", "Almacenamiento", "Stockage", "Speicher", "Armazenamento", "Хранилище", "Pamięć masowa"],
        ["Guide"] = ["Choose a local folder. Only metadata is read. Names stay in memory until you leave.", "Scegli una cartella locale. Si leggono solo i metadati. I nomi restano in memoria fino al cambio pagina.", "Elige una carpeta local. Solo se leen metadatos. Los nombres se conservan en memoria hasta salir.", "Choisissez un dossier local. Seules les métadonnées sont lues. Les noms restent en mémoire jusqu’au départ de la page.", "Lokalen Ordner wählen. Nur Metadaten werden gelesen. Namen bleiben bis zum Seitenwechsel im Arbeitsspeicher.", "Escolha uma pasta local. Só são lidos metadados. Os nomes ficam na memória até sair da página.", "Выберите локальную папку. Читаются только метаданные. Имена хранятся в памяти до выхода со страницы.", "Wybierz folder lokalny. Odczytywane są tylko metadane. Nazwy pozostają w pamięci do opuszczenia strony."],
        ["Volumes"] = ["Show local volumes", "Mostra volumi locali", "Ver volúmenes locales", "Afficher les volumes locaux", "Lokale Laufwerke anzeigen", "Ver volumes locais", "Показать локальные тома", "Pokaż woluminy lokalne"],
        ["Free"] = ["Available", "Disponibile", "Disponible", "Disponible", "Verfügbar", "Disponível", "Доступно", "Dostępne"],
        ["Pick"] = ["Choose folder", "Scegli cartella", "Elegir carpeta", "Choisir un dossier", "Ordner wählen", "Escolher pasta", "Выбрать папку", "Wybierz folder"],
        ["Exclude"] = ["Exclude by name, separated by ;", "Escludi per nome, separa con ;", "Excluir por nombre, separar con ;", "Exclure par nom, séparer par ;", "Namen ausschließen, mit ; trennen", "Excluir por nome, separar com ;", "Исключить по имени, разделитель ;", "Wyklucz nazwy oddzielone znakiem ;"],
        ["Start"] = ["Measure folder", "Misura cartella", "Medir carpeta", "Mesurer le dossier", "Ordner messen", "Medir pasta", "Измерить папку", "Zmierz folder"],
        ["Stop"] = ["Cancel", "Annulla", "Cancelar", "Annuler", "Abbrechen", "Cancelar", "Отменить", "Anuluj"],
        ["Busy"] = ["Measuring…", "Misurazione in corso…", "Midiendo…", "Mesure en cours…", "Messung läuft…", "A medir…", "Измерение…", "Pomiar…"],
        ["Done"] = ["Complete", "Completata", "Completa", "Terminée", "Abgeschlossen", "Concluída", "Готово", "Zakończono"],
        ["Limit"] = ["Entry limit reached", "Limite di elementi raggiunto", "Límite de elementos alcanzado", "Limite d’éléments atteinte", "Eintragsgrenze erreicht", "Limite de itens atingido", "Достигнут предел записей", "Osiągnięto limit wpisów"],
        ["Partial"] = ["Partial · Check access, links and mount points", "Parziale · Verifica accesso, collegamenti e punti di montaggio", "Parcial · Comprueba acceso, enlaces y montajes", "Partiel · Vérifiez les accès, liens et montages", "Unvollständig · Zugriffsrechte, Links und Einhängepunkte prüfen", "Parcial · Verifique acesso, ligações e montagens", "Неполные данные · Проверьте права, ссылки и точки монтирования", "Niepełne dane · Sprawdź dostęp, dowiązania i punkty montowania"],
        ["Cancelled"] = ["Cancelled · partial results", "Annullata · risultati parziali", "Cancelada · resultados parciales", "Annulée · résultats partiels", "Abgebrochen · Teilergebnisse", "Cancelada · resultados parciais", "Отменено · частичные результаты", "Anulowano · wyniki częściowe"],
        ["Logical"] = ["Logical", "Logica", "Lógico", "Logique", "Logisch", "Lógico", "Логический размер", "Rozmiar logiczny"],
        ["Allocated"] = ["Allocated", "Allocata", "Asignado", "Alloué", "Belegt", "Alocado", "Выделено", "Przydzielono"],
        ["Files"] = ["Files", "File", "Archivos", "Fichiers", "Dateien", "Ficheiros", "Файлы", "Pliki"],
        ["Excluded"] = ["Excluded", "Esclusi", "Excluidos", "Exclus", "Ausgeschlossen", "Excluídos", "Исключено", "Wykluczone"],
        ["Skipped"] = ["Skipped", "Saltati", "Omitidos", "Ignorés", "Übersprungen", "Ignorados", "Пропущено", "Pominięte"],
        ["Duplicates"] = ["Duplicates", "Duplicati", "Duplicados", "Doublons", "Duplikate", "Duplicados", "Дубликаты", "Duplikaty"],
        ["Documents"] = ["Documents", "Documenti", "Documentos", "Documents", "Dokumente", "Documentos", "Документы", "Dokumenty"],
        ["Media"] = ["Media", "Multimedia", "Multimedia", "Multimédia", "Medien", "Multimédia", "Медиа", "Multimedia"],
        ["Archives"] = ["Archives", "Archivi", "Comprimidos", "Archives", "Archive", "Arquivos", "Архивы", "Archiwa"],
        ["Applications"] = ["Applications", "Applicazioni", "Aplicaciones", "Applications", "Anwendungen", "Aplicações", "Приложения", "Aplikacje"],
        ["Other"] = ["Other", "Altro", "Otros", "Autres", "Sonstige", "Outros", "Прочее", "Inne"],
        ["Origins"] = ["Files by extension · largest first", "File per estensione · dal più grande", "Por extensión · mayores primero", "Par extension · taille décroissante", "Nach Dateiendung · größte zuerst", "Por extensão · maiores primeiro", "По расширению · сначала крупные", "Według rozszerzenia · największe najpierw"],
        ["Error"] = ["Unavailable · Check access and try again", "Non disponibile · Verifica l’accesso e riprova", "No disponible · Comprueba el acceso y vuelve a intentar", "Indisponible · Vérifiez les accès et réessayez", "Nicht verfügbar · Zugriff prüfen und erneut versuchen", "Indisponível · Verifique o acesso e tente novamente", "Недоступно · Проверьте права и повторите", "Niedostępne · Sprawdź dostęp i ponów próbę"],
        ["Maintenance"] = ["Maintenance", "Manutenzione", "Mantenimiento", "Maintenance", "Wartung", "Manutenção", "Обслуживание", "Konserwacja"],
        ["Scope"] = ["FaultWitness settings only", "Solo impostazioni di FaultWitness", "Solo ajustes de FaultWitness", "Paramètres de FaultWitness uniquement", "Nur FaultWitness-Einstellungen", "Apenas definições do FaultWitness", "Только настройки FaultWitness", "Tylko ustawienia FaultWitness"],
        ["Why"] = ["A temporary copy identical to saved settings after seven days can be set aside. Nothing is deleted.", "Puoi mettere da parte una copia temporanea identica alle impostazioni salvate dopo sette giorni. Nessun file viene eliminato.", "Puedes apartar una copia temporal idéntica a los ajustes guardados tras siete días. No se elimina nada.", "Après sept jours, une copie temporaire identique aux paramètres enregistrés peut être mise de côté. Aucun fichier supprimé.", "Nach sieben Tagen kann eine identische temporäre Einstellungskopie zurückgelegt werden. Es wird nichts gelöscht.", "Após sete dias, pode separar uma cópia temporária idêntica às definições guardadas. Nada é eliminado.", "Через семь дней можно отложить временную копию, идентичную сохранённым настройкам. Ничего не удаляется.", "Po siedmiu dniach można odłożyć tymczasową kopię identyczną z zapisanymi ustawieniami. Żaden plik nie zostanie usunięty."],
        ["Preview"] = ["Check temporary copy", "Verifica copia temporanea", "Revisar copia temporal", "Vérifier la copie temporaire", "Temporäre Kopie prüfen", "Verificar cópia temporária", "Проверить временную копию", "Sprawdź kopię tymczasową"],
        ["Empty"] = ["No eligible copy found or access unavailable.", "Nessuna copia idonea trovata oppure accesso non disponibile.", "No hay copia apta o falta acceso.", "Aucune copie admissible ou accès indisponible.", "Keine geeignete Kopie oder kein Zugriff.", "Sem cópia elegível ou sem acesso.", "Нет подходящей копии или нет доступа.", "Brak odpowiedniej kopii lub dostępu."],
        ["Only"] = ["Preview only on this system", "Solo anteprima su questo sistema", "Solo vista previa en este sistema", "Aperçu uniquement sur ce système", "Auf diesem System nur Vorschau", "Apenas pré-visualização neste sistema", "На этой системе доступен только просмотр", "Na tym systemie dostępny jest tylko podgląd"],
        ["Park"] = ["Set aside", "Metti da parte", "Apartar", "Mettre de côté", "Zurücklegen", "Separar", "Отложить", "Odłóż"],
        ["Undo"] = ["Restore", "Ripristina", "Restaurar", "Restaurer", "Wiederherstellen", "Restaurar", "Восстановить", "Przywróć"],
        ["Select"] = ["Select this copy", "Seleziona questa copia", "Seleccionar esta copia", "Sélectionner cette copie", "Diese Kopie auswählen", "Selecionar esta cópia", "Выбрать эту копию", "Wybierz tę kopię"],
        ["Confirm"] = ["Confirm rename", "Conferma rinomina", "Confirmar cambio de nombre", "Confirmer le renommage", "Umbenennen bestätigen", "Confirmar alteração do nome", "Подтвердить переименование", "Potwierdź zmianę nazwy"],
        ["Journal"] = ["Local journal", "Registro locale", "Registro local", "Journal local", "Lokales Protokoll", "Registo local", "Локальный журнал", "Dziennik lokalny"],
        ["Pending"] = ["Outcome unknown · Check the copy", "Esito sconosciuto · Verifica la copia", "Resultado desconocido · Revisa la copia", "Résultat inconnu · Vérifiez la copie", "Ergebnis unbekannt · Kopie prüfen", "Resultado desconhecido · Verifique a cópia", "Результат неизвестен · Проверьте копию", "Wynik nieznany · Sprawdź kopię"],
        ["Moved"] = ["Moved", "Spostati", "Movido", "Déplacé", "Verschoben", "Movido", "Перемещено", "Przeniesiono"],
        ["Freed"] = ["Freed", "Liberati", "Liberado", "Libéré", "Freigegeben", "Libertado", "Освобождено", "Zwolniono"],
        ["Blocked"] = ["Not moved · Recheck the copy and destination", "Spostamento non eseguito · Ricontrolla copia e destinazione", "Sin mover · Revisa copia y destino", "Déplacement bloqué · Vérifiez la copie et la destination", "Nicht verschoben · Kopie und Ziel prüfen", "Sem alteração · Verifique cópia e destino", "Не перемещено · Проверьте копию и назначение", "Nie przeniesiono · Sprawdź kopię i miejsce docelowe"],
    };
}

public sealed record DiskGroup(string Title, string Sizes, double Share, IReadOnlyList<DiskRow> Rows);
public sealed record DiskRow(string Name, string Sizes);
public sealed record ProfileRow(string Name, string Count, string Logical, string Allocated, string AccessibleName);

public sealed record MaintenanceJournalRow(string Timestamp, string Action, string Result);
