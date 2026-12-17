using System.Globalization;

namespace FaultWitness.App.Presentation;

internal static class OverviewLabels
{
    internal static string CodeFound(CultureInfo culture) => culture.Name switch
    {
        "it" => "Codice trovato",
        "de" => "Code gefunden",
        "es" => "Código encontrado",
        "fr" => "Code trouvé",
        "pl" => "Znaleziono kod",
        "pt" => "Código encontrado",
        "ru" => "Код найден",
        _ => "Code found"
    };

    internal static string AllFamilies(CultureInfo culture) => culture.Name switch
    {
        "it" => "Tutte le famiglie",
        "de" => "Alle Familien",
        "es" => "Todas las familias",
        "fr" => "Toutes les familles",
        "pl" => "Wszystkie rodziny",
        "pt" => "Todas as famílias",
        "ru" => "Все группы",
        _ => "All families"
    };

    internal static string FamilyIncidents(CultureInfo culture) => culture.Name switch
    {
        "it" => "Apri gli incidenti di questa famiglia",
        "de" => "Vorfälle dieser Familie öffnen",
        "es" => "Abrir incidentes de esta familia",
        "fr" => "Ouvrir les incidents de cette famille",
        "pl" => "Otwórz incydenty z tej rodziny",
        "pt" => "Abrir incidentes desta família",
        "ru" => "Открыть инциденты этой группы",
        _ => "Open incidents in this family"
    };
}
