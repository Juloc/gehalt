using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gehalt.Engine;

/// <summary>The deterministic reader of a payslip text (FullWorth's labels and rules, unchanged). Warnings are codes.</summary>
public static partial class PayslipTextParser
{
    private static readonly string[] GrossLabels = { "gesamtbrutto", "brutto gesamt", "steuerbrutto", "bruttoentgelt", "brutto" };
    private static readonly string[] NetLabels = { "nettoverdienst", "netto-entgelt", "netto entgelt", "netto" };
    private static readonly string[] PayoutLabels = { "auszahlungsbetrag", "zahlbetrag", "auszahlung", "überweisungsbetrag", "ueberweisungsbetrag", "überweisung" };
    private static readonly string[] WageTaxLabels = { "lohnsteuer", "lst" };
    private static readonly string[] SoliLabels = { "solidaritätszuschlag", "solidaritaetszuschlag", "soli" };
    private static readonly string[] ChurchLabels = { "kirchensteuer", "kist" };
    // Die knappen Kuerzel der Abzugszeilen stehen vorn: der volle Name steht auf vielen Abrechnungen noch einmal in
    // einer Tabelle der Beitragsgrundlagen, und dort ist die erste Zahl die Grundlage, nicht der Beitrag.
    private static readonly string[] PensionLabels = { "rv-beitrag", "rv beitrag", "rv an", "rv-an", "rentenversicherung" };
    private static readonly string[] UnemploymentLabels = { "av-beitrag", "av beitrag", "av an", "av-an", "arbeitslosenversicherung" };
    private static readonly string[] HealthLabels = { "kv-beitrag", "kv beitrag", "kv an", "kv-an", "krankenversicherung" };
    private static readonly string[] CareLabels = { "pv-beitrag", "pv beitrag", "pv an", "pv-an", "pflegeversicherung" };
    private static readonly string[] CompanyCarLabels = { "fahrzeug nutzung", "geldwerter vorteil", "firmenwagen", "pkw private nutzung", "pkw-nutzung", "pkw nutzung", "kfz-nutzung", "kfz nutzung" };
    private static readonly string[] BavLabels = { "an-direktvers. beitrag", "entgeltumw", "betriebliche altersvorsorge", "direktversicherung", "bav" };
    private static readonly string[] BavEmployerLabels = { "ag-zuschuss bav", "ag zuschuss bav", "arbeitgeber bav", "ag direktversicherung", "ag-direktvers. beitrag", "ag-direktversich" };
    private static readonly string[] BonusLabels = { "bonus", "prämie", "praemie", "sonderzahlung", "tantieme" };

    public static PayslipExtractionResult Parse(string text)
    {
        var normalized = Normalize(text);
        var lines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var detected = new List<string>();

        decimal? Pick(string name, string[] labels, string[]? excluding = null, bool wordStart = false)
        {
            var value = FindAmount(lines, labels, excluding, wordStart);
            if (value is not null) detected.Add(name);
            return value;
        }

        var period = FindPeriod(normalized);
        if (period is not null) detected.Add("Abrechnungszeitraum");
        var gross = Pick("Brutto", GrossLabels);
        var net = Pick("Netto", NetLabels);
        var payout = Pick("Auszahlung", PayoutLabels) ?? net;
        var wageTax = Pick("Lohnsteuer", WageTaxLabels);
        var soli = Pick("Solidaritätszuschlag", SoliLabels);
        var church = Pick("Kirchensteuer", ChurchLabels);
        var pension = Pick("Rentenversicherung", PensionLabels, wordStart: true);
        var unemployment = Pick("Arbeitslosenversicherung", UnemploymentLabels, wordStart: true);
        var health = Pick("Krankenversicherung", HealthLabels, wordStart: true);
        var care = Pick("Pflegeversicherung", CareLabels, wordStart: true);
        var car = Pick("Firmenwagen", CompanyCarLabels);
        var bavEmployer = Pick("bAV Arbeitgeber", BavEmployerLabels);
        var bav = Pick("bAV Arbeitnehmer", BavLabels, BavEmployerLabels);
        var bonus = Pick("Bonus", BonusLabels);

        decimal score = 0m;
        if (period is not null) score += 10m;
        if (gross is not null) score += 20m;
        if (net is not null) score += 20m;
        if (payout is not null) score += 10m;
        if (wageTax is not null) score += 10m;
        foreach (var value in new[] { pension, unemployment, health, care }) if (value is not null) score += 5m;
        if (soli is not null || church is not null || car is not null || bav is not null || bonus is not null) score += 10m;
        score = Math.Min(100m, score);

        var warnings = new List<string>();
        if (period is null) warnings.Add("reading.no_period");
        if (gross is null) warnings.Add("reading.no_gross");
        if (net is null) warnings.Add("reading.no_net");
        warnings.Add(score < 70m ? "reading.low_confidence" : "reading.check_values");

        return new PayslipExtractionResult(
            period, gross, net, payout, wageTax, soli, church, pension, unemployment, health, care,
            car, bav, bavEmployer, bonus, score, detected.Distinct().ToArray(), warnings);
    }

    public static PayslipExtractionResult Empty(string warning = "reading.no_text") => new(
        null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
        0m, Array.Empty<string>(), new[] { warning });

    /// <summary>
    /// Der Betrag der ersten Zeile, die das Etikett traegt. Auf einer Abrechnung stehen hinter dem Etikett oft zwei
    /// Spalten, "Monat" und "Jahr" (die Jahressumme seit Januar): gemeint ist der Monat, also die ERSTE Zahl.
    /// Dass hier einmal die letzte genommen wurde, machte aus 3.567 € Brutto im Februar die 11.134 € der
    /// Jahressumme - und jeder Monat sah aus wie ein Gehaltssprung.
    ///
    /// Hat eine Zeile drei Spalten (laufender Bezug, Monat gesamt, Jahr), gilt die mittlere.
    ///
    /// Zeilen mit "pauschal" sind Abgaben des Arbeitgebers, keine Abzuege des Arbeitnehmers; und eine Zeile mit
    /// vier oder mehr Betraegen ist die Tabelle der Beitragsgrundlagen unter der Abrechnung (Grundlage Monat und
    /// Jahr, Beitrag Monat und Jahr), in der die erste Zahl die Grundlage ist und nicht der Beitrag.
    /// </summary>
    private static decimal? FindAmount(IEnumerable<string> lines, IEnumerable<string> labels, string[]? excluding = null, bool wordStart = false)
    {
        foreach (var label in labels)
        {
            foreach (var line in lines)
            {
                if (!HasLabel(line, label, wordStart) || line.Contains("pauschal", StringComparison.OrdinalIgnoreCase)) continue;
                // A line of another field that holds this label as a part ("AG-Zuschuss bAV" for the employee's bAV) is not this field's line.
                if (excluding is not null && excluding.Any(other => line.Contains(other, StringComparison.OrdinalIgnoreCase))) continue;
                var matches = MoneyRegex().Matches(line);
                // No amount on the line ("Brutto/Netto-Abrechnung", "Lohnsteuerklasse 1"): nothing to read, not an error.
                if (matches.Count is 0 or >= 4) continue;
                // Mit einem Bonus im Monat stehen drei Spalten: der laufende Bezug, der Monat insgesamt und das Jahr.
                // Der Monat insgesamt ist die mittlere - er ist es, den "Summe gesetzlicher Abzuege" aufaddiert.
                var column = matches.Count == 3 ? 1 : 0;
                if (TryParseAmount(matches[column].Value, out var amount)) return Math.Abs(amount);
            }
        }
        return null;
    }

    // With wordStart no letter may stand right before the label: "av-beitrag" is not the end of "bav-beitrag" (review finding 5).
    private static bool HasLabel(string line, string label, bool wordStart)
    {
        for (var at = line.IndexOf(label, StringComparison.OrdinalIgnoreCase); at >= 0; at = line.IndexOf(label, at + 1, StringComparison.OrdinalIgnoreCase))
            if (!wordStart || at == 0 || !char.IsLetter(line[at - 1])) return true;
        return false;
    }

    private static DateOnly? FindPeriod(string text)
    {
        foreach (Match match in PeriodRegex().Matches(text))
        {
            if (int.TryParse(match.Groups[1].Value, out var month) && int.TryParse(match.Groups[2].Value, out var year)
                && month is >= 1 and <= 12 && year is >= 2000 and <= 2100)
                return new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        }

        // One pass over all names: the FIRST in the text wins, not the first in calendar order (review, month-name order).
        var named = MonthNameRegex().Match(text);
        if (named.Success && int.TryParse(named.Groups[2].Value, out var namedYear))
            return new DateOnly(namedYear, MonthNumber(named.Groups[1].Value), DateTime.DaysInMonth(namedYear, MonthNumber(named.Groups[1].Value)));
        return null;
    }

    private static int MonthNumber(string name) => name.ToLowerInvariant() switch
    {
        "januar" or "jan" => 1,
        "februar" or "feb" => 2,
        "märz" or "maerz" or "mrz" => 3,
        "april" or "apr" => 4,
        "mai" => 5,
        "juni" or "jun" => 6,
        "juli" or "jul" => 7,
        "august" or "aug" => 8,
        "september" or "sept" or "sep" => 9,
        "oktober" or "okt" => 10,
        "november" or "nov" => 11,
        _ => 12,
    };

    /// <summary>
    /// Hier stand ein eigener Zahlenleser, der <see cref="ImportNumber"/> fast nachbaute und an einer
    /// Stelle davon abwich: bei genau einem Punkt und keinem Komma ließ er ihn stehen, las "3.500"
    /// also als dreieinhalb statt als dreitausendfünfhundert. Auf einer Abrechnung ist jede Zahl ein
    /// Betrag mit zwei Nachkommastellen, also ist eine dreistellige Endgruppe immer eine Tausendergruppe.
    ///
    /// Genau davor warnt CLAUDE.md: jeder Importer hat einmal seinen eigenen Parser mitgebracht, und
    /// zwei davon lasen "1234.56" als 123456.
    /// </summary>
    private static bool TryParseAmount(string token, out decimal amount)
    {
        var raw = token.Replace("€", "", StringComparison.Ordinal)
            .Replace("EUR", "", StringComparison.OrdinalIgnoreCase);
        try
        {
            var parsed = ImportNumber.TryParse(raw, ImportNumber.ThreeDigitTail.Grouping);
            amount = parsed ?? 0m;
            return parsed.HasValue;
        }
        catch (FormatException)
        {
            amount = 0m;
            return false;
        }
    }

    // Every white space except the line break becomes one space (a no-break space too, so "rv an" matches), and a run
    // of blank lines becomes one line break: this bounds the whitespace runs the period pattern scans (review finding 9).
    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Replace('\r', '\n')) builder.Append(c != '\n' && (char.IsControl(c) || char.IsWhiteSpace(c)) ? ' ' : c);
        var spaced = Regex.Replace(builder.ToString(), "[ \\t]+", " ");
        return Regex.Replace(spaced, "\\n[ \\n]*", "\n").ToLowerInvariant();
    }

    [GeneratedRegex(@"(?<!\d)([-+]?\d{1,3}(?:[. ]\d{3})*(?:,\d{2})|[-+]?\d+(?:,\d{2})|(?<!\.)[-+]?\d+\.\d{2}(?![.\d]))(?:\s*(?:€|eur))?", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyRegex();

    [GeneratedRegex(@"(?:abrechnungs(?:monat|zeitraum)?|monat|für|fuer)?\s*[:\-]?\s*(?<!\d)(?<!\d[./-])(0?[1-9]|1[0-2])[./-](20\d{2})(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex PeriodRegex();

    [GeneratedRegex(@"\b(januar|jan|februar|feb|märz|maerz|mrz|april|apr|mai|juni|jun|juli|jul|august|aug|september|sept|sep|oktober|okt|november|nov|dezember|dez)\.?\s+(20\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex MonthNameRegex();
}
