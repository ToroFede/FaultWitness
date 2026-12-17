using System.Globalization;
using Avalonia.Media;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Platform;
using FaultWitness.Rules;

namespace FaultWitness.App.Presentation;

public sealed class SystemPresentation : PagePresentation
{
    private static readonly string[] InventoryOrder =
    [
        InventoryGroups.InventoryGroupOperatingSystem,
        InventoryGroups.InventoryGroupProcessorMemory,
        "InventoryGroupMemoryModules",
        InventoryGroups.InventoryGroupGraphics,
        "InventoryGroupDisplays",
        InventoryGroups.InventoryGroupFirmware,
        InventoryGroups.InventoryGroupStorage,
        "InventoryGroupPower",
        "InventoryGroupGaming",
        "InventoryGroupSecurity",
        InventoryGroups.InventoryGroupDrivers,
        "InventoryGroupUpdates"
    ];

    private static readonly string[] ProgramCategories =
        ["InventoryGroupApplications", "InventoryGroupServices", "InventoryGroupStartup"];

    private const int PageSize = 24;
    public int ResultColumns => CategoryIndex == 0 ? Inventory.Columns : 1;
    private InventoryGroupPresentation[] allGroups = [];
    private InventoryGroup?[] programGroups = [];
    private InventoryDevicePresentation[][] allProgramRows = [];
    private SystemInventorySnapshot? snapshot;
    private LocalizationService language = new();
    private string? culture;
    private string inventorySearch = string.Empty;
    private string programSearch = string.Empty;
    private int categoryIndex;
    private int programCategoryIndex;
    private int programPage;
    private int programResultCount;
    private bool showSources;
    private SystemOverviewFact[] machineFacts = [];
    private SystemOverviewFact[] programFacts = [];

    public LocalizedLabels Text { get; private set; } = new(new LocalizationService());
    public SystemInventoryLabels Labels { get; private set; } = new(new LocalizationService());
    public InventoryPresentation Inventory { get; private set; } = new();
    public string InventoryStatus { get; private set; } = string.Empty;
    public bool HasInventoryStatus => !HasInventory;
    public bool HasNoInventoryMatches => allGroups.Length > 0 && Inventory.Groups.Count == 0;
    public string RefreshLabel { get; private set; } = string.Empty;
    public bool IsBusy { get; private set; }
    public bool ShowPrograms { get; private set; }
    public bool HasInventory => allGroups.Length > 0;
    public IReadOnlyList<InventoryCategoryOption> SystemCategories { get; private set; } = [];
    public IReadOnlyList<string> ProgramFilters { get; private set; } = [];
    public IReadOnlyList<InventoryDevicePresentation> ProgramRows { get; private set; } = [];
    public string ProgramNote { get; private set; } = string.Empty;
    public string ProgramSource { get; private set; } = string.Empty;
    public string ProgramStatus { get; private set; } = string.Empty;
    public string ProgramResults { get; private set; } = string.Empty;
    public bool CanGoBack => programPage > 0;
    public bool CanGoForward => (programPage + 1) * PageSize < programResultCount;
    public bool HasProgramPages => programResultCount > PageSize;
    public bool HasProgramsSource => !string.IsNullOrEmpty(ProgramSource);
    public bool HasProgramNote => ProgramNote.Length > 0;
    public bool HasProgramStatus => ProgramStatus.Length > 0;
    public bool HasProgramResults => ProgramResults.Length > 0 &&
        (HasProgramPages || !string.IsNullOrWhiteSpace(programSearch) || !HasOverviewFacts);
    public string OverviewTitle => ShowPrograms ? Labels["InventoryPrograms"] : Text["LocalSystem"];
    public string OverviewHelp => Labels[ShowPrograms ? "InventoryProgramsOverview" : "InventorySystemOverview"];
    public bool ShowOverviewHelp => ShowPrograms || HasInventory;
    public IReadOnlyList<SystemOverviewFact> OverviewFacts => ShowPrograms ? programFacts : machineFacts;
    public bool HasOverviewFacts => OverviewFacts.Count > 0;
    public bool ShowOverviewIllustration => Inventory.Columns == 2;
    public string ActiveProgramCategory => ProgramFilters.ElementAtOrDefault(programCategoryIndex) ?? "";
    public int ProgramColumns => ProgramRows.Count > 1 ? Inventory.Columns : 1;
    public bool HasProgramRows => ProgramRows.Count > 0;
    public bool ShowSources
    {
        get => showSources;
        set
        {
            if (showSources == value) return;
            showSources = value;
            Changed();
        }
    }

    public string InventorySearch
    {
        get => inventorySearch;
        set
        {
            value ??= string.Empty;
            if (value == inventorySearch) return;
            inventorySearch = value;
            UpdateInventory();
            Changed();
        }
    }

    public int CategoryIndex
    {
        get => categoryIndex;
        set
        {
            if (value < 0 || value == categoryIndex) return;
            categoryIndex = value;
            UpdateInventory();
            Changed();
        }
    }

    public string ProgramSearch
    {
        get => programSearch;
        set
        {
            value ??= string.Empty;
            if (value == programSearch) return;
            programSearch = value;
            programPage = 0;
            UpdatePrograms();
            Changed();
        }
    }

    public int ProgramCategoryIndex
    {
        get => programCategoryIndex;
        set
        {
            if (value < 0 || value >= ProgramCategories.Length || value == programCategoryIndex) return;
            programCategoryIndex = value;
            programPage = 0;
            UpdatePrograms();
            Changed();
        }
    }

    public void SelectPrograms(bool programs)
    {
        if (ShowPrograms == programs) return;
        ShowPrograms = programs;
        Changed();
    }

    public void AdvancePrograms(int direction)
    {
        if (direction < 0 && !CanGoBack || direction > 0 && !CanGoForward) return;
        programPage += Math.Sign(direction);
        UpdatePrograms();
        Changed();
    }

    public void Refresh(MainViewModel source, string layoutClass)
    {
        language = source.Text;
        IsBusy = source.IsBusy;
        if (!ReferenceEquals(snapshot, source.SystemInventory) || culture != language.Culture.Name)
        {
            Text = new(language);
            Labels = new(language);
            culture = language.Culture.Name;
            var previous = ReferenceEquals(snapshot, source.SystemInventory) ? allGroups : [];
            snapshot = source.SystemInventory;
            var selectedCategory = allGroups.ElementAtOrDefault(categoryIndex - 1)?.Key;
            allGroups = Order(snapshot).Select(group => InventoryGroupPresentation.From(group, language)).ToArray();
            // Ordinals only have meaning within one acquisition, including after a locale switch.
            foreach (var (before, after) in previous.Zip(allGroups))
                foreach (var (oldRow, newRow) in before.Devices.Zip(after.Devices))
                    newRow.IsExpanded = oldRow.IsExpanded;
            categoryIndex = selectedCategory is null ? 0 : Array.FindIndex(allGroups, group => group.Key == selectedCategory) + 1;
            SystemCategories = [new(Labels["InventoryAllCategories"], ""), ..allGroups.Select(group => group.Category)];
            ProgramFilters = ProgramCategories.Select(key => Labels[key]).ToArray();
            programGroups = ProgramCategories.Select(key => snapshot.Groups.FirstOrDefault(group => group.Key == key)).ToArray();
            allProgramRows = programGroups.Select(group => group?.Devices
                .Select(device => InventoryDevicePresentation.From(device, language, isProgram: true))
                .Where(item => !item.IsSourceFailure)
                .OrderBy(item => item.Title, StringComparer.Create(language.Culture, true)).ToArray() ?? []).ToArray();
            machineFacts = allGroups.SelectMany(group => group.Devices).SelectMany(device => device.Fields)
                .Where(field => field.IsAvailable && field.Key is "InventoryOperatingSystem" or "InventoryProcessor" or "InventoryMemoryGiB")
                .DistinctBy(field => field.Key).Select(field => new SystemOverviewFact(field.Label, field.Value)).ToArray();
            programFacts = programGroups.Select((group, index) => group is not { Availability: InventoryAvailability.Available }
                || group.IsPartial && allProgramRows[index].Length == 0
                ? null
                : new SystemOverviewFact(ProgramFilters[index], group.IsPartial
                    ? Labels.Format("InventoryObservedMinimum", allProgramRows[index].Length)
                    : allProgramRows[index].Length.ToString("N0", language.Culture)))
                .OfType<SystemOverviewFact>().ToArray();
            UpdateInventory();
        }
        var columns = ColumnsFor(layoutClass);
        if (Inventory.Columns != columns)
            Inventory = new InventoryPresentation { Columns = columns, Groups = Inventory.Groups };
        RefreshLabel = HasInventory ? language.Get("ReadSystem") : Labels["InventoryReadLocal"];
        InventoryStatus = IsBusy ? language.Get("ReadingSources") : Labels["InventoryNotRead"];
        UpdatePrograms();
        Changed();
    }

    private void UpdateInventory()
    {
        var category = allGroups.ElementAtOrDefault(categoryIndex - 1)?.Key;
        var relevant = allGroups.Where(group => category is null || group.Key == category);
        Inventory = new InventoryPresentation
        {
            Columns = Inventory.Columns,
            Groups = relevant.Select(group => FilterGroup(group, inventorySearch.Trim()))
                .OfType<InventoryGroupPresentation>().ToArray()
        };
    }

    private InventoryGroupPresentation? FilterGroup(InventoryGroupPresentation group, string query)
    {
        if (query.Length == 0 || Contains(group.Name, query) || Contains(group.Source, query)) return group;
        var matches = group.Devices.Where(device => Matches(device, query)).ToArray();
        return matches.Length == 0 ? null : group with { Devices = matches };
    }

    private void UpdatePrograms()
    {
        var source = programGroups.ElementAtOrDefault(programCategoryIndex);
        var rows = allProgramRows.ElementAtOrDefault(programCategoryIndex) ?? [];
        var query = programSearch.Trim();
        var matches = query.Length == 0 ? rows : rows.Where(row => Matches(row, query)).ToArray();
        programResultCount = matches.Length;
        programPage = Math.Clamp(programPage, 0, Math.Max(0, (matches.Length - 1) / PageSize));
        var start = programPage * PageSize;
        ProgramRows = matches.Skip(start).Take(PageSize).ToArray();
        ProgramNote = source?.NoteKey is { } note ? Labels[note] : string.Empty;
        var unavailableSources = source?.Devices
            .Where(device => device.Fields.Count == 1 && device.Fields[0].Key == "InventorySourceStatus")
            .Select(device => (device.Source ?? string.Empty) + " — " + language.Get("InventoryAvailability" + device.Fields[0].Availability)) ?? [];
        ProgramSource = source?.Source is { } from
            ? Labels["InventorySource"] + " · " + string.Join(" · ", new[] { from }.Concat(unavailableSources))
            : string.Empty;
        ProgramStatus = source switch
        {
            null when HasInventory => Labels["InventoryProgramsUnavailable"],
            null => InventoryStatus,
            { Availability: not InventoryAvailability.Available } => language.Get("InventoryAvailability" + source.Availability),
            { IsPartial: true } => Labels["InventoryPartial"],
            _ when rows.Length == 0 => Labels["InventoryNothingReported"],
            _ => string.Empty
        };
        ProgramResults = matches.Length > 0
            ? Labels.Format("InventoryResults", start + 1, start + ProgramRows.Count, matches.Length)
            : rows.Length > 0 && query.Length > 0 ? Labels["InventoryNoMatch"] : string.Empty;
    }

    private bool Matches(InventoryDevicePresentation device, string query) =>
        Contains(device.Title, query) || Contains(device.Source, query) || device.Fields.Any(field => Contains(field.Display, query) || Contains(field.Source, query))
        || Contains(device.ModeList, query);

    private bool Contains(string value, string filter) =>
        language.Culture.CompareInfo.IndexOf(value, filter, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static IEnumerable<InventoryGroup> Order(SystemInventorySnapshot snapshot)
    {
        return snapshot.Groups.Where(group => !ProgramCategories.Contains(group.Key, StringComparer.Ordinal))
            .OrderBy(group =>
            {
                var index = Array.IndexOf(InventoryOrder, group.Key);
                return index < 0 ? int.MaxValue : index;
            });
    }

    public static int ColumnsFor(string layoutClass) => layoutClass == "large" ? 2 : 1;

    public sealed class InventoryPresentation
    {
        public IReadOnlyList<InventoryGroupPresentation> Groups { get; init; } = [];
        public int Columns { get; init; } = 1;
    }
}

public sealed record InventoryCategoryOption(string Label, string Count)
{
    public override string ToString() => Count.Length == 0 ? Label : $"{Label} · {Count}";
}

public sealed record SystemOverviewFact(string Label, string Value);

public sealed record InventoryGroupPresentation(
    string Key,
    string Name,
    string AccessibleName,
    string EmptyText,
    IReadOnlyList<InventoryDevicePresentation> Devices)
{
    public bool HasDevices => Devices.Count > 0;
    public required InventoryCategoryOption Category { get; init; }
    public bool HasEmptyMessage => !HasDevices && !HasCoverage;
    public bool HasCoverage => Coverage.Length > 0;
    public bool HasSource => Source.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Source { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string Coverage { get; init; } = string.Empty;
    public Geometry Icon => Key switch
    {
        "InventoryGroupOperatingSystem" or "InventoryGroupDisplays" or "InventoryGroupGraphics" => DisplayIcon,
        "InventoryGroupStorage" or "InventoryGroupDrivers" => StorageIcon,
        "InventoryGroupSecurity" => ShieldIcon,
        "InventoryGroupPower" => PowerIcon,
        "InventoryGroupUpdates" => UpdateIcon,
        _ => ChipIcon
    };

    private static readonly Geometry DisplayIcon = Geometry.Parse("M2,4 L22,4 L22,17 L2,17 Z M12,17 L12,21 M7,21 L17,21");
    private static readonly Geometry StorageIcon = Geometry.Parse("M5,4 L19,4 L22,13 L22,21 L2,21 L2,13 Z M2,13 L22,13 M6,17 L8,17");
    private static readonly Geometry ShieldIcon = Geometry.Parse("M4,5 L12,2 L20,5 L20,12 C20,17 16,20 12,22 C8,20 4,17 4,12 Z M8,12 L11,15 L16,9");
    private static readonly Geometry PowerIcon = Geometry.Parse("M12,2 L12,11 M6,5 A9,9 0 1 0 18,5");
    private static readonly Geometry UpdateIcon = Geometry.Parse("M21,10 A9,9 0 1 0 20,16 M21,4 L21,10 L15,10");
    private static readonly Geometry ChipIcon = Geometry.Parse("M5,5 L19,5 L19,19 L5,19 Z M9,9 L15,9 L15,15 L9,15 Z M9,2 L9,5 M15,2 L15,5 M9,19 L9,22 M15,19 L15,22 M2,9 L5,9 M2,15 L5,15 M19,9 L22,9 M19,15 L22,15");

    public static InventoryGroupPresentation From(InventoryGroup group, LocalizationService text)
    {
        var labels = new SystemInventoryLabels(text);
        var name = labels[group.Key];
        var devices = group.Devices.Select((device, index) =>
            InventoryDevicePresentation.From(device, text).ForComponent(index + 1, name)).ToArray();
        // Failed queries can supply a placeholder with every attribute unavailable.
        var observed = devices.Count(device => !device.IsSourceFailure && (device.HasTitle || device.Fields.Any(field => field.IsAvailable)));
        var partial = group.IsPartial || devices.Any(device => device.Fields.Any(field => !field.IsAvailable));
        var count = group.Availability != InventoryAvailability.Available || observed == 0 && partial
            ? string.Empty : labels.Format(group.IsPartial ? "InventoryObservedMinimum" : "InventoryDetected", observed);
        var status = group.Availability != InventoryAvailability.Available
            ? text.Get("InventoryAvailability" + group.Availability)
            : labels[partial ? "InventoryPartial" : "InventoryCollected"];
        var coverage = count.Length == 0 ? status : count + "  ·  " + status;
        return new(group.Key, name, name, text.Get("InventoryGroupEmpty"), devices)
        {
            Category = new(name, count.Length == 0 ? "" : $"{observed}{(group.IsPartial ? "+" : "")}"),
            Source = group.Source is { Length: > 0 } source ? labels["InventorySource"] + " · " + source : string.Empty,
            Note = group.NoteKey is { } note ? labels[note] : string.Empty,
            Coverage = coverage
        };
    }
}

public sealed record InventoryDevicePresentation(IReadOnlyList<InventoryFieldPresentation> Fields)
{
    public string Title { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string ModeList { get; init; } = string.Empty;
    public string ModeLabel { get; init; } = string.Empty;
    public bool HasModes => ModeList.Length > 0;
    public bool HasTitle => Title.Length > 0;
    public bool ShowProgramTitle => HasTitle && Heading.Length == 0;
    public bool HasSource => Source.Length > 0;
    public InventoryModesPresentation? DisplayModes => ModeList.Length > 0 ? new(ModeLabel, ModeList) : null;
    public bool IsSourceFailure { get; init; }
    public bool IsExpanded { get; set; }
    public string Heading { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public bool HasSummary => Summary.Length != 0;

    public InventoryDevicePresentation ForComponent(int ordinal, string category)
    {
        var model = Fields.FirstOrDefault(field => field.IsAvailable && field.Key is
            "InventoryGraphicsName" or "InventoryDisplayName" or "InventoryStorageModel" or "InventoryDriverName"
            or "InventoryMemoryPart" or "InventoryUpdateIdentifier" or "InventoryProcessor" or "InventoryOperatingSystem"
            or "InventoryBoardModel");
        var heading = (HasTitle ? Title : $"#{ordinal:00}") + "   " + (model?.Value ?? category);
        var role = Fields.FirstOrDefault(field => field.Key == "InventoryDisplayRole" && field.IsAvailable);
        if (role is not null) heading += "   ·   " + role.Value;
        var summary = Fields.Where(field => field != model && field.Key is
            "InventoryGraphicsDriverVersion" or "InventoryDriverVersion" or "InventoryDisplayDesktopMode"
            or "InventoryDisplayDesktopRefresh" or "InventoryStorageCapacityGiB" or "InventoryStorageBus"
            or "InventoryMemorySlot" or "InventoryMemoryGiB" or "InventoryUpdateInstalledOn")
            .Select(field => field.Display).Take(2).ToList();
        if (summary.Count == 0)
            summary.AddRange(Fields.Where(field => field != model).Take(1).Select(field => field.Display));
        var position = Fields.FirstOrDefault(field => field.Key == "InventoryDisplayPosition" && field.IsAvailable);
        if (position is not null && !summary.Contains(position.Display)) summary.Add(position.Display);
        return this with
        {
            Heading = heading,
            Summary = string.Join("   •   ", summary),
            IsExpanded = ordinal == 1
        };
    }

    public static InventoryDevicePresentation From(InventoryDevice device, LocalizationService text, bool isProgram = false)
    {
        var labels = new SystemInventoryLabels(text);
        var fields = device.Fields.Select(field => InventoryFieldPresentation.From(field, text)).ToArray();
        var heading = isProgram
            ? fields.FirstOrDefault(field => field.Key is "InventoryApplicationName" or "InventoryServiceDisplayName" or "InventoryStartupName"
                && field.IsAvailable)
              ?? fields.FirstOrDefault(field => field.Key == "InventoryServiceName" && field.IsAvailable)
            : fields.FirstOrDefault(field => field.Key == "InventoryDisplayNumber" && field.IsAvailable);
        var modes = fields.FirstOrDefault(field => field.Key == "InventoryDisplaySupportedModes" && field.IsAvailable);
        var title = heading is not null && heading.Key == "InventoryDisplayNumber"
            ? labels.Format("InventoryDisplayHeading", heading.Value) : heading?.Value ?? string.Empty;
        return new(fields.Where(field => !ReferenceEquals(field, heading) && !ReferenceEquals(field, modes)).ToArray())
        {
            Title = title,
            Source = device.Source is { Length: > 0 } source ? labels["InventorySource"] + " · " + source : string.Empty,
            ModeList = modes?.Value ?? string.Empty,
            ModeLabel = modes?.Label ?? string.Empty,
            IsSourceFailure = fields.Length == 1 && fields[0].Key == "InventorySourceStatus"
        };
    }
}

public sealed record InventoryModesPresentation(string Label, string Modes);

public sealed record InventoryFieldPresentation(string Display)
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public bool IsAvailable { get; init; }
    public bool HasSource => Source.Length > 0;

    public static InventoryFieldPresentation From(InventoryField field, LocalizationService text)
    {
        var labels = new SystemInventoryLabels(text);
        var notApplicable = field.ValueIsLocalizationKey && field.Value == "InventoryNotApplicable";
        var available = !notApplicable && field.Availability == InventoryAvailability.Available && !string.IsNullOrWhiteSpace(field.Value);
        var value = notApplicable ? labels["InventoryNotApplicable"] :
            available ? field.ValueIsLocalizationKey ? labels[field.Value!] : field.Value! :
            field.Availability == InventoryAvailability.Available ? labels["InventoryUndetected"] :
            text.Get("InventoryAvailability" + field.Availability);
        var key = field.Key;
        if (!key.StartsWith("Inventory", StringComparison.Ordinal) && labels["Inventory" + key] != "Inventory" + key)
            key = "Inventory" + key;
        var label = labels[key];
        return new(label + " · " + value)
        {
            Key = key,
            Label = label,
            Value = value,
            Source = field.Source is { } source ? labels["InventorySource"] + " · " + source : string.Empty,
            IsAvailable = available
        };
    }
}

public sealed class ReadinessPresentation : PagePresentation
{
    public LocalizedLabels Text { get; private set; } = new(new LocalizationService());
    public IReadOnlyList<ReadinessSourcePresentation> Sources { get; private set; } = [];
    public bool HasSources => Sources.Count > 0;
    public string EmptyTitle { get; private set; } = string.Empty;
    public string EmptyHelp { get; private set; } = string.Empty;
    public string RefreshLabel { get; private set; } = string.Empty;
    public string Purpose { get; private set; } = string.Empty;
    public string Summary { get; private set; } = string.Empty;

    public void Refresh(MainViewModel source)
    {
        Text = new(source.Text);
        Sources = source.Readiness.Select(item => ReadinessSourcePresentation.From(item, source.Text)).ToArray();
        EmptyTitle = source.Text.Get("ReadinessNotChecked");
        EmptyHelp = source.Text.Get("ReadinessEmptyHelp");
        RefreshLabel = source.Text.Get("CheckReadiness");
        Purpose = source.Text.Get("ReadinessHelp");
        Summary = source.Text.Get("ReadinessNoHealthScore");
        Changed();
    }
}

public sealed record ReadinessSourcePresentation(
    string Name,
    string Status,
    DiagnosticCapabilityStatus CapabilityStatus,
    string AccessibleName,
    string Detail,
    string NextAction,
    bool HasNextAction,
    string TechnicalDetailsLabel,
    string TechnicalAccessibleName,
    IReadOnlyList<ReadinessObservationPresentation> Observations)
{
    public bool HasObservations => Observations.Count > 0;
    public bool IsReady => CapabilityStatus == DiagnosticCapabilityStatus.Ready;
    public bool IsLimited => CapabilityStatus == DiagnosticCapabilityStatus.Limited;

    public static ReadinessSourcePresentation From(DiagnosticReadinessItem item, LocalizationService text)
    {
        var name = text.Get(item.NameKey);
        var status = text.Get("ReadinessStatus" + item.Status);
        var observationRows = item.Observations?.Select(value =>
            new ReadinessObservationPresentation(text.Get(value.NameKey) + ": " +
                (value.ValueIsLocalizationKey ? text.Get(value.Value) : value.Value))).ToArray() ?? [];
        var observationNames = item.Observations?.Select(value => text.Get(value.NameKey)).Distinct(StringComparer.Ordinal).ToArray() ?? [];
        var technical = text.Get("TechnicalDetails");
        var technicalName = name + " — " + technical + (observationNames.Length == 0 ? string.Empty : " — " + string.Join(", ", observationNames));
        var hasNextAction = !string.IsNullOrWhiteSpace(item.NextActionKey);
        return new(name, status, item.Status, name + " — " + status, text.Get(item.DetailKey),
            hasNextAction ? text.Get(item.NextActionKey!) : string.Empty, hasNextAction, technical, technicalName, observationRows);
    }
}

public sealed record ReadinessObservationPresentation(string Display);

public sealed class SettingsPresentation : PagePresentation
{
    private static readonly string[] LanguageCodes = ["system", "en", "it", "es", "fr", "de", "pt", "ru", "pl"];
    private static readonly int[] RetentionValues = [0, 7, 30, 90, 365];

    public LocalizedLabels Text { get; private set; } = new(new LocalizationService());
    public IReadOnlyList<string> Languages { get; private set; } = [];
    public IReadOnlyList<string> Themes { get; private set; } = [];
    public IReadOnlyList<string> Periods { get; private set; } = [];
    public IReadOnlyList<string> RetentionOptions { get; private set; } = [];
    public int LanguageIndex { get; private set; }
    public int ThemeIndex { get; private set; }
    public bool ReduceMotion { get; private set; }
    public bool UseSystemBackdrop { get; private set; }
    public int PeriodIndex { get; private set; }
    public int RetentionIndex { get; private set; }
    public string Release { get; private set; } = string.Empty;
    public static string ReleaseTitle => ReleaseIdentity.Name + " " + ReleaseIdentity.Label;
    public static string FullBuild => ReleaseIdentity.Build;
    public string RuleVersion { get; private set; } = string.Empty;
    public string License { get; private set; } = string.Empty;
    public string Privacy { get; private set; } = string.Empty;
    public string KeyboardHelp => Text["ShortcutHelp"].Replace("{0}", OperatingSystem.IsMacOS() ? "⌘ F" : "Ctrl + F", StringComparison.Ordinal);
    public string RetentionHelp { get; private set; } = string.Empty;

    public void Refresh(MainViewModel source)
    {
        var text = source.Text;
        Text = new(text);
        Languages = [text.Get("SystemDefault"), "English", "Italiano", "Español", "Français", "Deutsch", "Português", "Русский", "Polski"];
        Themes = [text.Get("ThemeSystem"), text.Get("ThemeLight"), text.Get("ThemeDark")];
        Periods = [text.Get("PeriodDay"), text.Get("PeriodWeek"), text.Get("PeriodMonth")];
        RetentionOptions = RetentionValues.Select(days => days == 0 ? text.Get("DoNotRetain") : text.Format("Days", days)).ToArray();
        LanguageIndex = Math.Max(0, Array.IndexOf(LanguageCodes, source.Settings.Language));
        ThemeIndex = (int)source.Settings.Theme;
        ReduceMotion = source.Settings.ReduceMotion;
        UseSystemBackdrop = source.Settings.UseSystemBackdrop;
        PeriodIndex = Math.Min(2, (int)source.Settings.Period);
        RetentionIndex = Math.Max(0, Array.IndexOf(RetentionValues, source.Settings.RetentionDays));
        Release = ReleaseIdentity.Display;
        RuleVersion = text.Get("RuleDatabase") + " " + RuleCatalog.DatabaseVersion;
        License = text.Get("License") + ": MIT";
        Privacy = text.Get("PrivacyStatement");
        RetentionHelp = text.Get("RetentionHelp");
        Changed();
    }

    public static string LanguageCodeAt(int index) => LanguageCodes[index];
    public static AppTheme ThemeAt(int index) => (AppTheme)index;
    public static AnalysisPeriod PeriodAt(int index) => (AnalysisPeriod)index;
    public static int RetentionDaysAt(int index) => RetentionValues[index];
}

public sealed class ExportSupportPresentation : PagePresentation
{
    public LocalizedLabels Text { get; private set; } = new(new LocalizationService());
    public IReadOnlyList<string> Formats { get; private set; } = [];
    public IReadOnlyList<string> Scopes { get; private set; } = [];
    public IReadOnlyList<string> DetailLevels { get; private set; } = [];
    public bool Detailed { get; private set; }
    public string PrivacyNotice => Text[Detailed ? "ShareMinWarning" : "ShareMinNotice"];
    public string BundleNotice => Text[Detailed ? "BundleContents" : "ShareMinBundle"];
    public int FormatIndex { get; private set; }
    public int ScopeIndex { get; private set; }
    public string Preview { get; private set; } = string.Empty;
    public IReadOnlyList<ReportPreviewLine> PreviewLines { get; private set; } = [];
    public string BundleEvents { get; private set; } = string.Empty;
    public bool ShowBundle => FormatIndex == (int)ExportFormat.Bundle && BundleEvents.Length != 0;
    public string CopyLabel => Text[IsJsonPreview ? "CopyJson" : "CopyForSupport"];
    public bool IsJsonPreview => FormatIndex == (int)ExportFormat.Json;
    public string PreviewNote { get; private set; } = string.Empty;
    public bool HasAnalysis { get; private set; }
    public bool IsBusy { get; private set; }
    public bool HasPreviewNote => PreviewNote.Length > 0;
    public bool CanExport => HasAnalysis && !IsBusy;

    public void Refresh(MainViewModel source, ExportFormat format, bool selectedOnly, string preview, string? events = null, bool detailed = false)
    {
        Text = new(source.Text);
        HasAnalysis = source.HasAnalysis;
        IsBusy = source.IsBusy;
        Detailed = detailed;
        DetailLevels = [source.Text.Get("ShareMinSummary"), source.Text.Get("ShareMinDetailed")];
        Formats = [source.Text.Get("ExportSummary"), "HTML", "JSON", source.Text.Get("ExportBundle")];
        Scopes = source.Selected is null
            ? [source.Text.Get("EntireAnalysis")]
            : [source.Text.Get("EntireAnalysis"), source.Text.Get("SelectedIncident")];
        FormatIndex = (int)format;
        ScopeIndex = selectedOnly && source.Selected is not null ? 1 : 0;
        Preview = preview.Length <= MainWindow.PreviewCharacterLimit ? preview : preview[..MainWindow.PreviewCharacterLimit];
        PreviewLines = format == ExportFormat.Json ? [] : ReportPreviewLine.Format(Preview);
        BundleEvents = events is null ? string.Empty : events[..Math.Min(events.Length, MainWindow.PreviewCharacterLimit)];
        PreviewNote = preview.Length > MainWindow.PreviewCharacterLimit || events?.Length > MainWindow.PreviewCharacterLimit ? source.Text.Get("PreviewExcerpt") : string.Empty;
        Changed();
    }
}

public sealed class ClearDataConfirmationPresentation(LocalizationService text)
{
    public LocalizedLabels Text { get; } = new(text);
}
