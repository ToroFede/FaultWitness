using System.Resources;
using FaultWitness.Localization;

namespace FaultWitness.App.Presentation;

public sealed class SystemInventoryLabels(LocalizationService language)
{
    private static readonly ResourceManager Resources = new(
        "FaultWitness.App.Presentation.SystemInventoryStrings", typeof(SystemInventoryLabels).Assembly);

    public string this[string key] => Resources.GetString(key, language.Culture) ?? language.Get(key);
    public string Format(string key, params object[] values) => string.Format(language.Culture, this[key], values);
}
