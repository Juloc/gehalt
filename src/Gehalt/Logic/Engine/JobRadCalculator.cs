namespace Gehalt.Engine;

/// <summary>
/// Der anbieterneutrale Dienstrad-/JobRad-Rechner (Issue #179): keine zweite Steuer-/SV-Engine, sondern zwei
/// Aufrufe der bestehenden <see cref="GermanCompensationCalculator"/> - einmal ohne, einmal mit dem Rad im
/// Profil - und der Unterschied zwischen beiden ist die Antwort. Die einzige neue Rechenlogik hier betrifft,
/// was die allgemeine Gehaltsberechnung naturgemäß nicht kennt: die 0,25-%-Regel selbst, den Leasing-/Barkauf-
/// Vergleich und die Rentenpunkte.
/// </summary>
public static class JobRadCalculator
{
    public static JobRadResult Compare(JobRadComparisonRequest request)
    {
        Validate(request);
        var leasing = request.Leasing;
        // Ein Dienstrad-Vergleich meint einen normalen, durchgehend beschäftigten Monat und ein volles Jahr: ein
        // unterjähriger Beschäftigungszeitraum würde alle Jahresdifferenzen mit dem Anteil der Monate skalieren
        // und sie dann noch einmal durch 12 teilen. Beide Seiten werden deshalb ohne Beschäftigungszeitraum gerechnet.
        var salary = request.Salary with { EmploymentStart = null, EmploymentEnd = null };
        var year = TaxYearTable.Resolve(salary);
        var withProfile = WithJobRadProfile(salary, leasing);

        var without = GermanCompensationCalculator.Calculate(salary);
        var withJobRad = GermanCompensationCalculator.Calculate(withProfile);
        var comparison = GermanCompensationCalculator.Compare(new(Left: salary, Right: withProfile));

        // Netto pro Monat: die Jahresdifferenz eines vollen Jahres auf zwölf Monate verteilt - dieselbe
        // 12-Monats-Basis wie "Netto normaler Monat" im übrigen Compensation-Modul.
        var netMonthlyImpact = Round(comparison.CashNetDeltaAnnual / 12m);

        var (totalLeaseCost, cashPurchaseCost, difference) = CostComparison(leasing, request.CashAlternative, netMonthlyImpact);
        var pension = PensionImpact(salary, leasing, year, without, withJobRad);
        var benefits = SocialBenefitEstimates(salary, year, withProfile);

        // Der Arbeitgeber spart nur seinen eigenen SV-Anteil: das Bruttogehalt, das er weniger an den Arbeitnehmer
        // zahlt, geht als Leasingrate an den Leasinggeber und ist keine Ersparnis (die Leasingrate selbst steht
        // schon oben in "Netto pro Monat" und in den Gesamtkosten, nicht noch einmal hier).
        var savings = Round((without.SocialInsurance.EmployerTotalAnnual - withJobRad.SocialInsurance.EmployerTotalAnnual) / 12m);
        var employer = new JobRadEmployerImpact(savings, leasing.EmployerSubsidyMonthly, Round(savings - leasing.EmployerSubsidyMonthly));

        return new JobRadResult(
            Round(leasing.MonthlyTaxableBenefit),
            netMonthlyImpact,
            Round(totalLeaseCost),
            Round(cashPurchaseCost),
            Round(difference),
            pension,
            benefits,
            employer,
            without,
            withJobRad,
            without.Assumptions);
    }

    private static void Validate(JobRadComparisonRequest request)
    {
        var l = request.Leasing;
        var c = request.CashAlternative;
        if (l.ListPriceGross < 0m) throw new ArgumentOutOfRangeException(nameof(l.ListPriceGross));
        if (l.MonthlyLeasingRateGross < 0m) throw new ArgumentOutOfRangeException(nameof(l.MonthlyLeasingRateGross));
        if (l.TermMonths < 1) throw new ArgumentOutOfRangeException(nameof(l.TermMonths));
        if (l.EmployerSubsidyMonthly < 0m) throw new ArgumentOutOfRangeException(nameof(l.EmployerSubsidyMonthly));
        if (l.EmployeeInsuranceServiceMonthly < 0m) throw new ArgumentOutOfRangeException(nameof(l.EmployeeInsuranceServiceMonthly));
        if (l.TakeoverPricePercentOfList < 0m) throw new ArgumentOutOfRangeException(nameof(l.TakeoverPricePercentOfList));
        if (l.TakeoverPriceFixed < 0m) throw new ArgumentOutOfRangeException(nameof(l.TakeoverPriceFixed));
        if (c.ActualPurchasePrice < 0m) throw new ArgumentOutOfRangeException(nameof(c.ActualPurchasePrice));
        if (c.AnnualInsuranceCost < 0m) throw new ArgumentOutOfRangeException(nameof(c.AnnualInsuranceCost));
        if (c.AnnualServiceCost < 0m) throw new ArgumentOutOfRangeException(nameof(c.AnnualServiceCost));
        if (c.FinancingCostTotal < 0m) throw new ArgumentOutOfRangeException(nameof(c.FinancingCostTotal));
    }

    /// <summary>
    /// Das Gehaltsprofil MIT dem Rad - reine Eingabekonstruktion, keine neue Engine-Logik. Gehaltsumwandlung
    /// senkt das Bruttogehalt um den vom Arbeitnehmer tatsächlich umgewandelten Anteil (Rate abzüglich
    /// Arbeitgeberzuschuss - der Zuschuss ist das Geld des Arbeitgebers, nicht das des Arbeitnehmers); der
    /// geldwerte Vorteil kommt über <see cref="CompensationBenefitInput.TaxableBenefitMonthly"/> zurück in die
    /// Steuer- UND SV-Bemessungsgrundlage (§ 8 Abs. 2 EStG i. V. m. § 1 SvEV - beides, nicht nur die Steuer).
    /// Gehaltsextra (§ 3 Nr. 37 EStG) rührt das Bruttogehalt gar nicht erst an: es ist ohnehin steuer- und
    /// SV-frei. Separat abgerechnete Versicherung/Service ist echter Netto-Aufwand in beiden Fällen.
    /// </summary>
    private static CompensationProfileInput WithJobRadProfile(CompensationProfileInput salary, JobRadLeasingInput leasing)
    {
        var employeeConverted = Math.Max(0m, leasing.MonthlyLeasingRateGross - leasing.EmployerSubsidyMonthly);
        var reducedGross = leasing.SalaryConversion ? Math.Max(0m, salary.AnnualGross - employeeConverted * 12m) : salary.AnnualGross;

        var jobRadBenefit = new CompensationBenefitInput(
            "JobRad",
            EmployerCostMonthly: 0m,
            PersonalValueMonthly: 0m,
            TaxableBenefitMonthly: leasing.MonthlyTaxableBenefit,
            EmployeeCostMonthly: leasing.EmployeeInsuranceServiceMonthly);

        return salary with
        {
            AnnualGross = reducedGross,
            Benefits = [.. salary.Benefits ?? [], jobRadBenefit]
        };
    }

    private static (decimal TotalLeaseCost, decimal CashPurchaseCost, decimal Difference) CostComparison(
        JobRadLeasingInput leasing, JobRadCashPurchaseInput cash, decimal netMonthlyImpact)
    {
        // Was das Rad den Arbeitnehmer tatsächlich kostet: der monatliche Netto-Verlust (er enthält schon den
        // Steuer- und SV-Vorteil der Umwandlung, den Arbeitgeberzuschuss und eine getrennt bezahlte
        // Versicherung/Service; bei Gehaltsextra zahlt der Arbeitgeber die Rate, es bleibt nur die Versicherung)
        // über die Laufzeit, plus der Übernahmepreis am Ende. Die Steuer auf den Preisvorteil beim Übernahmepreis
        // ist bewusst nicht eingerechnet (grobe Schätzung, ändert die Kaufentscheidung nicht). Die Barkauf-Seite
        // ist, was tatsächlich fließt; Positiv in der Differenz heißt: Leasing ist günstiger.
        var totalLease = -netMonthlyImpact * leasing.TermMonths + leasing.TakeoverPrice;

        var years = leasing.TermMonths / 12m;
        var totalCash = cash.ActualPurchasePrice + cash.FinancingCostTotal
            + cash.AnnualInsuranceCost * years + cash.AnnualServiceCost * years;

        return (totalLease, totalCash, totalCash - totalLease);
    }

    /// <summary>
    /// Entgeltpunkte (§ 63, § 70 SGB VI): beitragspflichtiges Bruttoentgelt (gekappt an der RV-Beitragsbemessungs-
    /// grenze) geteilt durch das Durchschnittsentgelt desselben Jahres. Der Rentenbeitrag selbst ist schon
    /// gekappt zurückgerechnet - <see cref="SocialInsuranceBreakdown.PensionAnnual"/> geteilt durch den halben
    /// Beitragssatz ergibt exakt die gekappte Bemessungsgrundlage zurück, ohne die Kappung hier ein zweites Mal
    /// nachzubilden (und ohne dafür ein weiteres Feld quer durch die bestehende Engine zu ziehen).
    /// </summary>
    private static JobRadPensionImpact PensionImpact(
        CompensationProfileInput salary, JobRadLeasingInput leasing, TaxYearParameters year,
        CompensationCalculationResult without, CompensationCalculationResult withJobRad)
    {
        if (!leasing.SalaryConversion || salary.PensionInsuranceEnabled == false)
            return new JobRadPensionImpact(0m, 0m, false, year.CurrentPensionValueMonthly, year.AverageEarningsAnnual);

        var baseWithout = PensionBase(without, year);
        var baseWith = PensionBase(withJobRad, year);
        var ceiling = year.PensionCeilingAnnual(salary.StateCode);
        // Massgeblich ist, ob das Entgelt AUCH NACH der Umwandlung noch an der Grenze liegt - dann hat die
        // Kappung, nicht die Umwandlung, das Entgelt bestimmt, und es entsteht kein Rentenverlust. Lag es
        // ohne die Umwandlung an der Grenze und faellt durch sie erstmals darunter, ist das ein echter,
        // wenn auch kleiner, Verlust - genau den bildet deltaBase unten unabhaengig von dieser Kennzeichnung ab.
        var aboveCeiling = baseWith >= ceiling - 0.01m;

        var deltaBase = Math.Max(0m, baseWithout - baseWith);
        var lostPointsPerYear = deltaBase / year.AverageEarningsAnnual;
        var lostPointsOverTerm = lostPointsPerYear * (leasing.TermMonths / 12m);
        var monthlyReduction = lostPointsOverTerm * year.CurrentPensionValueMonthly;

        return new JobRadPensionImpact(
            Math.Round(lostPointsOverTerm, 4),
            Round(monthlyReduction),
            aboveCeiling,
            year.CurrentPensionValueMonthly,
            year.AverageEarningsAnnual);
    }

    private static decimal PensionBase(CompensationCalculationResult result, TaxYearParameters year) =>
        year.PensionEmployeeRate <= 0m ? 0m : result.SocialInsurance.PensionAnnual / year.PensionEmployeeRate;

    /// <summary>
    /// Krankengeld/ALG I/Elterngeld (Issue #179, Abschnitt 4): keine dritte Sozialleistungs-Engine, sondern der
    /// Delta-Ansatz, den das Issue selbst als ausreichend nennt - die Differenz im beitragspflichtigen
    /// Monatsentgelt (Bargehalt plus geldwerte Vorteile, wie in der SV-Bemessung, gekappt an der Grenze der
    /// jeweiligen Leistung) mal der Ersatzquote. Jede Zahl ist ausdrücklich eine Schätzung
    /// (<see cref="JobRadBenefitEstimate.IsEstimate"/>) und <see cref="JobRadBenefitEstimate.Basis"/> nennt die
    /// verwendete Quote im Klartext, statt eine Genauigkeit zu behaupten, die die tatsächlichen
    /// Bemessungszeiträume, Deckel und Ausnahmen dieser Leistungen nicht hergeben.
    /// </summary>
    private static IReadOnlyList<JobRadBenefitEstimate> SocialBenefitEstimates(
        CompensationProfileInput salary, TaxYearParameters year, CompensationProfileInput withJobRad)
    {
        // Krankengeld wird an der KV-Grenze berechnet, ALG I und Elterngeld an der RV-Grenze.
        var healthCeiling = year.HealthCareCeilingAnnual / 12m;
        var pensionCeiling = year.PensionCeilingAnnual(salary.StateCode) / 12m;
        var payWithout = ContributoryMonthlyPay(salary);
        var payWith = ContributoryMonthlyPay(withJobRad);
        var healthDelta = Math.Max(0m, Math.Min(payWithout, healthCeiling) - Math.Min(payWith, healthCeiling));
        var pensionDelta = Math.Max(0m, Math.Min(payWithout, pensionCeiling) - Math.Min(payWith, pensionCeiling));
        if (healthDelta <= 0m && pensionDelta <= 0m) return [];

        // § 149 SGB III: 67 % statt 60 %, wenn mindestens ein Kind im Sinne des Leistungsentgelts zu
        // berücksichtigen ist - hier über die ohnehin im Profil gepflegte Kinderzahl angenähert.
        var algRate = salary.ChildrenUnder25 > 0 ? 0.67m : 0.60m;

        return
        [
            new JobRadBenefitEstimate(
                "Krankengeld",
                Round(-healthDelta * 0.70m),
                true,
                "70 % des Bruttoentgeltausfalls (§ 47 SGB V) - der eigene 90-%-Nettodeckel bleibt unberücksichtigt"),
            new JobRadBenefitEstimate(
                "Arbeitslosengeld I",
                Round(-pensionDelta * algRate),
                true,
                $"{algRate * 100m:0} % des pauschalierten Nettoentgeltausfalls (§ 149 SGB III), ohne die tatsächliche Leistungsgruppe"),
            new JobRadBenefitEstimate(
                "Elterngeld",
                Round(-pensionDelta * 0.65m),
                true,
                "65 % des Nettoentgeltausfalls (§ 2 BEEG) - nur relevant, wenn die Umwandlung in den Bemessungszeitraum fällt")
        ];
    }

    /// <summary>Beitragspflichtiges Monatsentgelt: Bargehalt, Bonus, Dienstwagen-Vorteil und die anderen geldwerten Vorteile.</summary>
    private static decimal ContributoryMonthlyPay(CompensationProfileInput profile)
    {
        var cash = Math.Max(0m, profile.AnnualGross + profile.AnnualBonus);
        var car = GermanCompensationCalculator.CompanyCarTaxableBenefitAnnual(profile.CompanyCar ?? new CompanyCarInput());
        var benefits = (profile.Benefits ?? []).Sum(b => Math.Max(0m, b.TaxableBenefitMonthly) * 12m);
        return (cash + car + benefits) / 12m;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
