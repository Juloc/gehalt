using Gehalt.Engine;

namespace Gehalt.Engine.Tests;

public sealed class PayslipParserTests
{
    [Fact]
    public void Parse_ExtractsCommonGermanPayslipFields()
    {
        const string text = """
            Abrechnungsmonat 08/2026
            Gesamtbrutto 5.000,00 EUR
            Nettoverdienst 3.112,34 EUR
            Auszahlungsbetrag 3.012,34 EUR
            Lohnsteuer 735,10 EUR
            Solidaritätszuschlag 0,00 EUR
            Kirchensteuer 0,00 EUR
            RV AN 465,00 EUR
            AV AN 65,00 EUR
            KV AN 420,00 EUR
            PV AN 102,56 EUR
            Firmenwagen 250,00 EUR
            Entgeltumwandlung 100,00 EUR
            AG-Zuschuss bAV 15,00 EUR
            Bonus 500,00 EUR
            """;

        var result = PayslipTextParser.Parse(text);

        Assert.Equal(new DateOnly(2026, 8, 31), result.Period);
        Assert.Equal(5_000m, result.GrossPay);
        Assert.Equal(3_112.34m, result.NetPay);
        Assert.Equal(3_012.34m, result.Payout);
        Assert.Equal(735.10m, result.WageTax);
        Assert.Equal(465m, result.PensionInsurance);
        Assert.Equal(65m, result.UnemploymentInsurance);
        Assert.Equal(420m, result.HealthInsurance);
        Assert.Equal(102.56m, result.CareInsurance);
        Assert.Equal(250m, result.CompanyCarTaxableBenefit);
        Assert.Equal(100m, result.BavEmployee);
        Assert.Equal(15m, result.BavEmployer);
        Assert.Equal(500m, result.Bonus);
        Assert.True(result.ConfidencePercent >= 70m);
    }

    [Fact]
    public void Parse_LowInformationTextReturnsWarnings()
    {
        var result = PayslipTextParser.Parse("Abrechnung September 2026");

        Assert.Equal(new DateOnly(2026, 9, 30), result.Period);
        Assert.Null(result.GrossPay);
        Assert.Null(result.NetPay);
        Assert.True(result.ConfidencePercent < 70m);
        Assert.NotEmpty(result.Warnings);
    }

    // Das Layout, das viele Lohnprogramme drucken: je Zeile "Monat  Jahr" (Jahressumme seit Januar), die
    // Abzuege als Kuerzel, darunter eine Tabelle der Beitragsgrundlagen. Alle Zahlen sind erfunden.
    [Fact]
    public void Parse_ReadsTheMonthColumnNotTheYearToDateColumn()
    {
        const string text = """
            Muster GmbH
            Lohn- und Gehaltsabrechnung 02.2026
            Eintrittsdatum 01.09.2020
            1000 Gehalt  3.000,00  * * *
            5100 Pkw private Nutzung  250,00  * * *
            7130 AG-Direktversich. lfd.  80,00
            GESAMTBRUTTO: 3.330,00  10.000,00
            Lohnsteuer 100,00  800,00
            KV-Beitrag AN² 270,00  540,00
            RV-Beitrag AN 300,00  600,00
            AV-Beitrag AN 40,00  80,00
            PV-Beitrag AN¹ 70,00  140,00
            Summe gesetzlicher Abzüge -780,00
            NETTOVERDIENST: 2.550,00  7.500,00
            7000 Entgeltumw.Altersv.lfd. -200,00
            Summe sonst. Abzüge/Zuzahlungen -500,00
            ZAHLBETRAG: 2.050,00
            Pauschale Lohnsteuer 6,00
            Pauschaler Solidaritätszuschlag 0,30
            WERTE:  Monat  Jahr  SV-Brutto  Monat  Jahr  AG-Ant. (M)²  AG-Ant. (J)²
            Steuerbrutto: 3.100,00  10.000,00  Krankenversicherung: 3.100,00  6.200,00  270,00  540,00
            Rentenversicherung: 3.100,00  6.200,00  300,00  600,00
            Pflegeversicherung: 3.100,00  6.200,00  60,00  120,00
            """;

        var result = PayslipTextParser.Parse(text);

        Assert.Equal(new DateOnly(2026, 2, 28), result.Period);
        Assert.Equal(3_330m, result.GrossPay);
        Assert.Equal(2_550m, result.NetPay);
        Assert.Equal(2_050m, result.Payout);
        Assert.Equal(100m, result.WageTax);
        Assert.Equal(300m, result.PensionInsurance);
        Assert.Equal(40m, result.UnemploymentInsurance);
        Assert.Equal(270m, result.HealthInsurance);
        Assert.Equal(70m, result.CareInsurance);
        Assert.Equal(250m, result.CompanyCarTaxableBenefit);
        Assert.Equal(200m, result.BavEmployee);
        Assert.Equal(80m, result.BavEmployer);
        // "Pauschaler Solidaritaetszuschlag" zahlt der Arbeitgeber; ein Soli des Arbeitnehmers steht hier nicht.
        Assert.Null(result.SolidaritySurcharge);
        Assert.Null(result.Bonus);
    }

    // Mit einem Bonus im Monat steht das Brutto in einer Zeile mit dem Wort "Sonst.Bezug", und die Tabellenraender
    // der Texterkennung kommen als senkrechte Striche mit. Der Monat bleibt die erste Zahl.
    [Fact]
    public void Parse_ReadsTheMonthWhenARowCarriesTableBordersAndABonusLabel()
    {
        const string text = """
            Lohn- und Gehaltsabrechnung 06.2026
            GESAMTBRUTTO: Sonst.Bezug Gesamt: 5.000,00 | Jahressumme 27.000,00
            NETTOVERDIENST: 3.300,00 | 18.700,00
            ZAHLBETRAG: 3.000,00
            """;

        var result = PayslipTextParser.Parse(text);

        Assert.Equal(new DateOnly(2026, 6, 30), result.Period);
        Assert.Equal(5_000m, result.GrossPay);
        Assert.Equal(3_300m, result.NetPay);
        Assert.Equal(3_000m, result.Payout);
    }

    // Mit einem Bonus hat jede Abzugszeile drei Spalten: laufender Bezug, Monat gesamt, Jahr. Der Monat gesamt ist die
    // mittlere Zahl; die Summe der Abzuege der Abrechnung ergibt sich aus ihr. Alle Zahlen sind erfunden.
    [Fact]
    public void Parse_TakesTheMonthTotalWhenARowHasThreeColumns()
    {
        const string text = """
            Lohn- und Gehaltsabrechnung 11.2025
            GESAMTBRUTTO: 5.000,00 40.000,00
            Lohnsteuer 280,00 350,00 1.700,00
            KV-Beitrag AN² 130,00 400,00 3.400,00
            RV-Beitrag AN 144,00 440,00 3.700,00
            AV-Beitrag AN 20,00 60,00 520,00
            PV-Beitrag AN¹ 37,00 110,00 970,00
            Summe gesetzlicher Abzüge -1.360,00
            NETTOVERDIENST: 3.640,00 33.000,00
            AG-Direktvers. Beitrag 81,56
            AN-Direktvers. Beitrag 210,43
            V8011 Fahrzeug Nutzung -330,00
            ZAHLBETRAG: 3.071,00
            """;

        var result = PayslipTextParser.Parse(text);

        Assert.Equal(350m, result.WageTax);
        Assert.Equal(400m, result.HealthInsurance);
        Assert.Equal(440m, result.PensionInsurance);
        Assert.Equal(60m, result.UnemploymentInsurance);
        Assert.Equal(110m, result.CareInsurance);
        Assert.Equal(5_000m - 350m - 400m - 440m - 60m - 110m, result.NetPay!.Value + 0m);
        Assert.Equal(210.43m, result.BavEmployee);
        Assert.Equal(81.56m, result.BavEmployer);
        // Die Zeile "Fahrzeug Nutzung" ist der ganze Sachbezug des Dienstwagens - brutto minus er ist das Vertragsgehalt.
        Assert.Equal(330m, result.CompanyCarTaxableBenefit);
    }

    // Review 2026-12-13 finding 1: a label line without an amount threw ArgumentOutOfRangeException (matches[0] of an empty list).
    // Without the fix this input throws; with it the header line is skipped.
    [Fact]
    public void LabelLineWithoutAmount_IsSkipped_NotAnError()
    {
        var result = PayslipTextParser.Parse("Brutto/Netto-Abrechnung\nNetto 2.000,00\nLohnsteuerklasse 1");

        Assert.Null(result.GrossPay);
        Assert.Equal(2_000m, result.NetPay);
        Assert.Contains("reading.no_gross", result.Warnings);
    }

    // Review finding 2: the dot-decimal alternative read the front of a date or of a MM.YYYY period as money
    // ("27.02" of "27.02.2026", "02.20" of "02.2026"). Without the boundaries the payout is 27.02 and the gross is 2.20.
    [Fact]
    public void DateOnALabelLine_IsNotReadAsMoney()
    {
        Assert.Equal(2_345.67m, PayslipTextParser.Parse("Auszahlung am 27.02.2026 2.345,67").Payout);

        var header = PayslipTextParser.Parse("Brutto/Netto-Abrechnung 02.2026\nNetto 2.000,00");
        Assert.Null(header.GrossPay);
        Assert.Equal(2_000m, header.NetPay);
    }

    [Fact]
    public void DotLeaderAmount_IsStillRead()
    {
        Assert.Equal(3_500m, PayslipTextParser.Parse("Lohnsteuer ..... 3.500,00").WageTax);
        Assert.Equal(12.34m, PayslipTextParser.Parse("Lohnsteuer 12.34").WageTax);
    }

    // Review finding 3: the period was the first MM.YYYY anywhere, also the tail of a full date.
    // Without the boundaries the first input reads 2020-09-30 (of "01.09.2020") and the second reads March 2026 (of "05.03.2026").
    [Theory]
    [InlineData("Eintrittsdatum 01.09.2020\nAbrechnung 02.2026", 2026, 2, 28)]
    [InlineData("Abrechnung Februar 2026\nDruckdatum 05.03.2026", 2026, 2, 28)]
    public void Period_IsNotTheTailOfAFullDate(string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), PayslipTextParser.Parse(text).Period);
    }

    // Finding 4 (payslip part): "Dez. 2026" and "Dez 2026" were not read. Without the short names no period is found.
    [Theory]
    [InlineData("Abrechnung Dez. 2026", 2026, 12, 31)]
    [InlineData("Abrechnung Dez 2026", 2026, 12, 31)]
    [InlineData("Abrechnung Sept. 2026", 2026, 9, 30)]
    public void Period_ReadsShortMonthNames(string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), PayslipTextParser.Parse(text).Period);
    }

    // Month names go by text order, not calendar order: without the fix "Januar 2020" (earlier in the calendar) wins.
    [Fact]
    public void Period_FirstMonthNameInTheText_Wins()
    {
        Assert.Equal(new DateOnly(2026, 12, 31), PayslipTextParser.Parse("Abrechnung Dezember 2026, Eintritt seit Januar 2020").Period);
    }

    // Finding 9 hardening: a text that is mostly blank must not hang the period regex (cubic on one long whitespace run).
    // Without the collapse of blank lines this input takes minutes.
    [Theory]
    [InlineData('\n')]
    [InlineData('\u2003')]
    public void Period_AfterALongBlankRun_ReturnsAtOnce(char blank)
    {
        var text = new string(blank, 20_000) + "Abrechnung 02.2026";
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = PayslipTextParser.Parse(text);

        Assert.Equal(new DateOnly(2026, 2, 28), result.Period);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));
    }

    // The no-break space stands for a space: without the change "rv an" does not match "rv\u00A0an".
    [Fact]
    public void NoBreakSpace_IsASpace()
    {
        Assert.Equal(144m, PayslipTextParser.Parse("RV\u00A0AN 144,00").PensionInsurance);
    }

    // Review finding 5: a label inside another label put the value into the wrong field.
    // Without the fix "AG-Zuschuss bAV 50,00" also fills the employee's bAV (label "bav"), and "bAV-Beitrag 100,00"
    // fills unemployment insurance (label "av-beitrag", the end of "bav-beitrag").
    [Fact]
    public void EmployerBavLine_IsNotTheEmployeesBav()
    {
        var result = PayslipTextParser.Parse("AG-Zuschuss bAV 50,00");

        Assert.Equal(50m, result.BavEmployer);
        Assert.Null(result.BavEmployee);
    }

    [Fact]
    public void BavContributionLine_IsNotUnemploymentInsurance()
    {
        var result = PayslipTextParser.Parse("bAV-Beitrag 100,00\nAV-Beitrag 45,50");

        Assert.Equal(45.50m, result.UnemploymentInsurance);
        Assert.Equal(100m, result.BavEmployee);
        Assert.Null(PayslipTextParser.Parse("bAV-Beitrag 100,00").UnemploymentInsurance);
    }
}
