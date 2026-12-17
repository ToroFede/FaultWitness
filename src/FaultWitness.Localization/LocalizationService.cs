using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;

namespace FaultWitness.Localization;

public sealed class LocalizationService
{
    private static readonly ResourceManager Resources = new("FaultWitness.Localization.Strings", typeof(LocalizationService).Assembly);
    private static readonly ConcurrentDictionary<string, HashSet<string>> Labels = new(StringComparer.Ordinal);

    // Assessment text can also contain citations and values copied from a report.
    // Only literal translations of built-in messages may cross a summary boundary.
    public bool IsResourceValue(string value) => Labels.GetOrAdd(Culture.Name, static name =>
        Resources.GetResourceSet(CultureInfo.GetCultureInfo(name), true, true)!
            .Cast<DictionaryEntry>().Select(item => item.Value).OfType<string>()
            .Where(item => !item.Contains('{')).ToHashSet(StringComparer.Ordinal)).Contains(value);

    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");
    public string Selection { get; private set; } = "system";
    public event EventHandler? Changed;
    public IReadOnlyList<CultureInfo> SupportedCultures { get; } = new[] { "en", "it", "es", "fr", "de", "pt", "ru", "pl" }.Select(CultureInfo.GetCultureInfo).ToList();
    public void SetCulture(string cultureName)
    {
        Selection = cultureName;
        var requested = cultureName == "system" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : cultureName;
        Culture = SupportedCultures.FirstOrDefault(item => item.Name == requested) ?? CultureInfo.GetCultureInfo("en");
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public string Get(string key) => Resources.GetString(key, Culture) ?? Resources.GetString(key, CultureInfo.GetCultureInfo("en")) ?? key;
    public string Format(string key, params object[] values) => string.Format(Culture, Get(key), values);
}
