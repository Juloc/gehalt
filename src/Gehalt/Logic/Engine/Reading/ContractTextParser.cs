using System.Text.RegularExpressions;

namespace Gehalt.Engine;

/// <summary>The deterministic reader of a contract text: what a keyword pins down, the rest stays empty. Warnings are codes.</summary>
public static partial class ContractTextParser
{
    public static ContractExtractionResult Empty(string warning = "reading.no_text") =>
        new(null, null, null, null, null, null, null, null, null, null, [], 0m, [], [warning]);

    public static ContractExtractionResult Parse(string text)
    {
        var flat = Regex.Replace(text.Replace(' ', ' '), @"[ \t]+", " ");
        var detected = new List<string>();
        var warnings = new List<string>();
        T? Found<T>(string label, T? value) where T : struct { if (value is not null) detected.Add(label); return value; }
        string? FoundText(string label, string? value) { if (value is not null) detected.Add(label); return value; }

        var kind = Regex.IsMatch(flat, @"(?i)nachtrag|änderungsvereinbarung|aenderungsvereinbarung|ergänzungsvereinbarung|änderungsvertrag")
            ? ContractKinds.Addendum
            : Regex.IsMatch(flat, @"(?i)arbeitsvertrag|anstellungsvertrag|dienstvertrag") ? ContractKinds.Contract : null;
        var validFrom = Found("Gültig ab", ValidFrom(flat));
        var gross = Found("Bruttogehalt", GrossMonthly(flat, warnings));
        var hours = Found("Wochenstunden", Decimal(flat, @"(?i)(\d{1,2}(?:[.,]\d{1,2})?)\s*(?:wochenstunden|stunden\s*(?:pro|je|in der|/)\s*woche|std\.?\s*/\s*woche|stunden wöchentlich)", ImportNumber.ThreeDigitTail.Decimal));
        var vacation = Found("Urlaubstage", Decimal(flat, @"(?i)urlaub[^.\n]{0,80}?(\d{2}(?:,\d)?)\s*(?:arbeitstage|werktage|urlaubstage|tage)", ImportNumber.ThreeDigitTail.Decimal)
            ?? Decimal(flat, @"(?i)(\d{2}(?:,\d)?)\s*(?:arbeitstage|werktage|urlaubstage)\s*(?:pro|je|im)\s*(?:kalender)?jahr", ImportNumber.ThreeDigitTail.Decimal));
        var car = Regex.IsMatch(flat, @"(?i)dienstwagen|firmenwagen|dienstfahrzeug") ? (bool?)true : null;
        if (car is not null) detected.Add("Dienstwagen");
        var bav = Found("bAV Arbeitgeberanteil", Decimal(flat, @"(?i)(?:arbeitgeber(?:zuschuss|anteil)|zuschuss des arbeitgebers)[^.\n]{0,100}?(\d{1,5}(?:[.,]\d{2})?)\s*(?:€|eur)"));
        var notice = FoundText("Kündigungsfrist", Notice(flat));
        var employer = FoundText("Arbeitgeber", Employer(flat));

        var score = 0m;
        if (validFrom is not null) score += 25m;
        if (gross is not null) score += 30m;
        if (kind is not null) score += 10m;
        if (employer is not null) score += 10m;
        if (hours is not null) score += 10m;
        if (vacation is not null) score += 10m;
        if (notice is not null) score += 5m;
        if (validFrom is null) warnings.Add("reading.no_valid_from");
        if (gross is null) warnings.Add("reading.no_gross");
        warnings.Add("reading.parser_only");
        return new(validFrom, kind, employer, gross, hours, vacation, car, bav, notice, null, [], Math.Min(100m, score), detected.Distinct().ToArray(), warnings);
    }

    // Eine Zahl aus einem Dokument liest ImportNumber, nie eine Kultur: "5.400" sind bei einem Betrag
    // fuenftausendvierhundert, "37.5" bei Stunden siebenunddreissigeinhalb - das entscheidet die Art des Feldes.
    private static decimal? Decimal(string text, string pattern, ImportNumber.ThreeDigitTail tail = ImportNumber.ThreeDigitTail.Grouping)
    {
        var match = Regex.Match(text, pattern);
        if (!match.Success) return null;
        try { return ImportNumber.TryParse(match.Groups[1].Value, tail); }
        catch (FormatException) { return null; }
    }

    private static DateOnly? ValidFrom(string text)
    {
        var match = Regex.Match(text, @"(?i)(?:\bab(?: dem)?|beginnt am|beginn des arbeitsverhältnisses|gültig ab|mit wirkung (?:zum|ab dem|vom)|rückwirkend zum|wirksam ab)[^\d\n]{0,20}(\d{1,2})\.\s?(\d{1,2})\.\s?(\d{4})");
        if (!match.Success) return null;
        return int.TryParse(match.Groups[3].Value, out var y) && int.TryParse(match.Groups[2].Value, out var m) && int.TryParse(match.Groups[1].Value, out var d)
               && y is >= 1980 and <= 2100 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m)
            ? new DateOnly(y, m, d)
            : null;
    }

    // Ein Monatsbetrag steht neben "Bruttogehalt", "Bruttomonatsgehalt" oder "monatliches Gehalt"; ein
    // Jahresbetrag wird durch zwoelf geteilt und als solcher gekennzeichnet.
    private static decimal? GrossMonthly(string text, List<string> warnings)
    {
        // Ein Nachtrag nennt das neue Gehalt im Satz, nicht an einem Etikett: "erhaelt ab 01.01.2026 eine
        // Grundgehaltserhoehung auf brutto 3.240.- Euro". Dabei sind "3.240.-", "3.100,-" und ein Umbruch zwischen
        // Zahl und "Euro" gewoehnlich - die Zahl endet vor dem Strich.
        var raised = Decimal(text, @"(?i)auf\s+brutto\s+(\d{1,3}(?:\.\d{3})+|\d+)(?:,\d{1,2})?[.,]?-?\s*(?:€|eur)");
        if (raised is not null) return raised;
        var monthly = Decimal(text, @"(?i)(?<!jahres)(?:brutto\s*monats\s*gehalt|bruttomonatsgehalt|monatliche(?:s|n)?\s*(?:brutto)?\s*(?:gehalt|vergütung)|bruttogehalt|bruttovergütung|brutto(?:-)?entgelt)[^\d\n]{0,60}(\d{1,3}(?:\.\d{3})*(?:,\d{1,2})?|\d+(?:,\d{1,2})?)\s*(?:€|eur)");
        if (monthly is not null) return monthly;
        var yearly = Decimal(text, @"(?i)(?:jahresbrutto(?:gehalt)?|jahresgehalt|bruttojahresgehalt|jahresvergütung)[^\d\n]{0,60}(\d{1,3}(?:\.\d{3})*(?:,\d{1,2})?)\s*(?:€|eur)");
        if (yearly is null) return null;
        warnings.Add("reading.annual_converted");
        return Math.Round(yearly.Value / 12m, 2);
    }

    private static string? Notice(string text)
    {
        var match = Regex.Match(text, @"(?i)kündigungsfrist[^\d\n]{0,60}(\d{1,2}\s*(?:wochen|monat\w*|tage\w*)[^.\n]{0,60})");
        return match.Success ? match.Groups[1].Value.Trim().TrimEnd(',', ';') : null;
    }

    private static string? Employer(string text)
    {
        var match = Regex.Match(text, @"(?i)zwischen\s+(?:der\s+|dem\s+|der firma\s+)?([^\n,(]{3,80}?(?:GmbH(?: & Co\. KG)?|mbH|AG|SE|KG|UG|GbR|e\. ?V\.))");
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }
}
