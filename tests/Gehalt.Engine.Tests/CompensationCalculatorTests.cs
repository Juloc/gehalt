using Gehalt.Engine;

namespace Gehalt.Engine.Tests;

public sealed class CompensationCalculatorTests
{
    [Fact]
    public void IncomeTax2026_UsesTaxFreeAllowance()
    {
        Assert.Equal(0m, GermanCompensationCalculator.IncomeTax(12_348m, 2026));
        // The tax is floored to the full euro (DECISIONS 24): the first euro of tax is reached 8 euros above the
        // allowance (y = 0,0008: (914,51 y + 1.400) y = 1,12); 7 euros above still give 0,98 -> 0.
        Assert.Equal(0m, GermanCompensationCalculator.IncomeTax(12_355m, 2026));
        Assert.True(GermanCompensationCalculator.IncomeTax(12_356m, 2026) > 0m);
    }

    [Fact]
    public void IncomeTax2026_Uses42PercentZoneFormula()
    {
        // 0,42 × 100.000 − 11.135,63 = 30.864,37 -> rounded down to the full euro (§32a Abs. 1 Satz 6 EStG).
        var tax = GermanCompensationCalculator.IncomeTax(100_000m, 2026);
        Assert.Equal(30_864m, tax);
    }

    [Fact]
    public void WageTax2026_Class1MatchesBmfReferenceWithinOneCentPerMonth()
    {
        var profile = BasicProfile(60_000m) with
        {
            TaxClass = 1,
            ChildrenUnder25 = 0,
            ChildlessCareSurcharge = true,
            HealthInsuranceAdditionalRatePercent = 2.5m
        };

        var tax = GermanCompensationCalculator.WageTax(60_000m, profile with { TaxYear = 2026 });

        // BMF PAP 2026 reference: RE4=500000 cents/month, STKL=1, KVZ=2.50, PVZ=1
        // => Lohnsteuer 785.83 EUR/month; the annual tax is rounded down to the full euro: 9.430 EUR = 785.83 /12.
        Assert.Equal(9_430m, tax.EstimatedIncomeTaxAnnual);
        Assert.InRange(tax.EstimatedIncomeTaxAnnual / 12m, 785.83m, 785.84m);
    }

    [Fact]
    public void TaxClasses_ChangeEstimatedNetInExpectedDirection()
    {
        var class1 = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with { TaxClass = 1 });
        var class3 = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with { TaxClass = 3 });
        var class5 = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with { TaxClass = 5 });

        Assert.True(class3.EstimatedCashNetAnnual > class1.EstimatedCashNetAnnual);
        Assert.True(class1.EstimatedCashNetAnnual > class5.EstimatedCashNetAnnual);
    }

    [Fact]
    public void TaxClass4Factor_ReducesClass4WageTax()
    {
        var normal = GermanCompensationCalculator.WageTaxCurrentYear(60_000m, BasicProfile(60_000m) with
        {
            TaxClass = 4,
            TaxClass4Factor = 1m
        });
        var factored = GermanCompensationCalculator.WageTaxCurrentYear(60_000m, BasicProfile(60_000m) with
        {
            TaxClass = 4,
            TaxClass4Factor = 0.8m
        });

        Assert.Equal(Math.Round(normal.EstimatedIncomeTaxAnnual * 0.8m, 2, MidpointRounding.AwayFromZero), factored.EstimatedIncomeTaxAnnual);
        Assert.True(factored.EstimatedIncomeTaxAnnual < normal.EstimatedIncomeTaxAnnual);
    }

    [Fact]
    public void CompanyCar_AutomaticallyChoosesQuarterRuleForQualifyingElectricCar()
    {
        var input = new CompanyCarInput(
            Enabled: true,
            ListPrice: 80_000m,
            VehicleType: "electric",
            AcquisitionDate: new DateOnly(2026, 1, 1));

        Assert.Equal(0.25m, GermanCompensationCalculator.DetermineCompanyCarListPriceFactor(input));
    }

    [Fact]
    public void CompanyCar_2026HybridNeeds80KmOrLowCo2ForHalfRule()
    {
        var qualifying = new CompanyCarInput(
            Enabled: true,
            ListPrice: 50_000m,
            VehicleType: "hybrid",
            AcquisitionDate: new DateOnly(2026, 1, 1),
            ElectricRangeKm: 80m,
            Co2GramsPerKm: 60m);
        var notQualifying = qualifying with { ElectricRangeKm = 70m };

        Assert.Equal(0.5m, GermanCompensationCalculator.DetermineCompanyCarListPriceFactor(qualifying));
        Assert.Equal(1m, GermanCompensationCalculator.DetermineCompanyCarListPriceFactor(notQualifying));
    }

    [Fact]
    public void CompanyCar_DailyCommuteMethodUsesActualDays()
    {
        var monthly = GermanCompensationCalculator.CompanyCarTaxableBenefitAnnual(new CompanyCarInput(
            Enabled: true,
            ListPrice: 50_000m,
            TaxableListPriceFactor: 1m,
            VehicleType: "manual",
            OneWayCommuteKm: 30m,
            CommuteMethod: "monthly"));
        var daily = GermanCompensationCalculator.CompanyCarTaxableBenefitAnnual(new CompanyCarInput(
            Enabled: true,
            ListPrice: 50_000m,
            TaxableListPriceFactor: 1m,
            VehicleType: "manual",
            OneWayCommuteKm: 30m,
            CommuteMethod: "daily",
            CommuteDaysPerMonth: 5));

        Assert.True(daily < monthly);
    }

    [Fact]
    public void CompanyCar_UsesOnePercentAndCommuteMethod()
    {
        var annual = GermanCompensationCalculator.CompanyCarTaxableBenefitAnnual(new CompanyCarInput(
            Enabled: true,
            ListPrice: 50_000m,
            TaxableListPriceFactor: 1m,
            OneWayCommuteKm: 30m));

        Assert.Equal(11_400m, annual);
    }

    [Fact]
    public void CompanyCar_QuarterFactorReducesTaxableBenefit()
    {
        var annual = GermanCompensationCalculator.CompanyCarTaxableBenefitAnnual(new CompanyCarInput(
            Enabled: true,
            ListPrice: 50_000m,
            TaxableListPriceFactor: 0.25m,
            OneWayCommuteKm: 30m));

        Assert.Equal(2_850m, annual);
    }

    [Fact]
    public void FullWorth_CompanyCarDoesNotDoubleSubtractCashImpact()
    {
        var withoutCar = GermanCompensationCalculator.Calculate(BasicProfile(60_000m));
        var withCar = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with
        {
            CompanyCar = new CompanyCarInput(
                Enabled: true,
                ListPrice: 50_000m,
                TaxableListPriceFactor: 1m,
                OneWayCommuteKm: 20m,
                PrivateAlternativeCostMonthly: 600m)
        });

        var fullWorthDelta = withCar.FullWorthCompensationValueAnnual - withoutCar.FullWorthCompensationValueAnnual;
        Assert.Equal(withCar.CompanyCar.EstimatedEffectivePersonalValueAnnual, fullWorthDelta);
    }

    [Fact]
    public void AnnualTaxAllowance_ReducesEstimatedWageTax()
    {
        var normal = GermanCompensationCalculator.WageTaxCurrentYear(60_000m, BasicProfile(60_000m));
        var withAllowance = GermanCompensationCalculator.WageTaxCurrentYear(60_000m, BasicProfile(60_000m) with { AnnualTaxAllowance = 2_000m });

        Assert.True(withAllowance.EstimatedIncomeTaxAnnual < normal.EstimatedIncomeTaxAnnual);
    }

    [Fact]
    public void ChildlessCareSurcharge_DoesNotApplyBelowAge23()
    {
        var under23 = GermanCompensationCalculator.Calculate(BasicProfile(50_000m) with
        {
            ChildrenUnder25 = 0,
            Age = 22,
            ChildlessCareSurcharge = true
        });
        var age23 = GermanCompensationCalculator.Calculate(BasicProfile(50_000m) with
        {
            ChildrenUnder25 = 0,
            Age = 23,
            ChildlessCareSurcharge = true
        });

        Assert.True(age23.SocialInsurance.CareAnnual > under23.SocialInsurance.CareAnnual);
    }

    [Fact]
    public void InsuranceExemptions_RemoveConfiguredRvAndAvContributions()
    {
        var exempt = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with
        {
            PensionInsuranceEnabled = false,
            UnemploymentInsuranceEnabled = false
        });

        Assert.Equal(0m, exempt.SocialInsurance.PensionAnnual);
        Assert.Equal(0m, exempt.SocialInsurance.UnemploymentAnnual);
        Assert.Equal(0m, exempt.SocialInsurance.EmployerPensionAnnual);
        Assert.Equal(0m, exempt.SocialInsurance.EmployerUnemploymentAnnual);
    }

    [Fact]
    public void BavLimits_AreDerivedFromCurrentPensionCeiling()
    {
        Assert.Equal(8_496m, GermanCompensationCalculator.BavTaxFreeLimit);
        Assert.Equal(4_248m, GermanCompensationCalculator.BavSocialFreeLimit);
    }

    [Fact]
    public void FullWorth_BavIncludesEmployeeAndEmployerInvestedAmount()
    {
        var withoutBav = GermanCompensationCalculator.Calculate(BasicProfile(60_000m));
        var withBav = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with
        {
            OccupationalPension = new OccupationalPensionInput(
                EmployeeContributionMonthly: 100m,
                EmployerContributionMonthly: 50m)
        });

        var expectedDelta = withBav.OccupationalPension.TotalInvestedAnnual
            - withBav.OccupationalPension.EstimatedCurrentNetSacrificeAnnual;
        var actualDelta = withBav.FullWorthCompensationValueAnnual - withoutBav.FullWorthCompensationValueAnnual;
        Assert.Equal(expectedDelta, actualDelta);
    }

    [Fact]
    public void SocialInsurance_IsCappedAtContributionCeilings()
    {
        var lower = GermanCompensationCalculator.Calculate(BasicProfile(150_000m));
        var higher = GermanCompensationCalculator.Calculate(BasicProfile(250_000m));

        Assert.Equal(lower.SocialInsurance.TotalAnnual, higher.SocialInsurance.TotalAnnual);
        Assert.Equal(lower.SocialInsurance.EmployerTotalAnnual, higher.SocialInsurance.EmployerTotalAnnual);
    }

    [Fact]
    public void ChildlessCareSurcharge_IncreasesEmployeeContribution()
    {
        var childless = GermanCompensationCalculator.Calculate(BasicProfile(50_000m) with
        {
            ChildrenUnder25 = 0,
            ChildlessCareSurcharge = true
        });
        var parent = GermanCompensationCalculator.Calculate(BasicProfile(50_000m) with
        {
            ChildrenUnder25 = 1,
            ChildlessCareSurcharge = false
        });

        Assert.True(childless.SocialInsurance.CareAnnual > parent.SocialInsurance.CareAnnual);
    }

    [Fact]
    public void Inflation_Adjusts2023SalaryTo2026PurchasingPower()
    {
        var adjusted = InflationIndex.AdjustForPurchasingPower(
            50_000m,
            new DateOnly(2023, 12, 31),
            new DateOnly(2026, 7, 31));

        Assert.InRange(adjusted, 53_810m, 53_820m);
    }

    [Fact]
    public void Negotiation_SeparatesNominalAndRealRaise()
    {
        var result = InflationIndex.Analyze(new SalaryNegotiationRequest(
            50_000m,
            new DateOnly(2023, 12, 31),
            54_000m,
            57_000m,
            3m,
            new DateOnly(2026, 7, 31)));

        Assert.Equal(8m, result.CurrentNominalChangePercent);
        Assert.True(result.CurrentRealChangePercent < 1m);
        Assert.True(result.DesiredRealChangePercent > result.CurrentRealChangePercent);
        Assert.True(result.SuggestedReferenceSalary > result.PurchasingPowerMaintenanceSalary);
    }

    [Fact]
    public void Comparison_ReturnsNetAndFullWorthDeltas()
    {
        var current = BasicProfile(60_000m);
        var offer = current with
        {
            Name = "Offer",
            AnnualGross = 66_000m,
            Benefits = new[] { new CompensationBenefitInput("Deutschlandticket", 49m, 49m) }
        };

        var result = GermanCompensationCalculator.Compare(new CompensationComparisonRequest(current, offer));

        Assert.True(result.CashNetDeltaAnnual > 0m);
        Assert.True(result.FullWorthValueDeltaAnnual > result.CashNetDeltaAnnual);
    }

    [Fact]
    public void RegularMonthNet_IsIndependentOfBonusAndSalaryCount()
    {
        const decimal monthly = 3_240m;
        var profile = BasicProfile(monthly * 13m) with
        {
            SalaryPaymentsPerYear = 13,
            AnnualBonus = 4_000m,
            OccupationalPension = new OccupationalPensionInput(EmployeeContributionMonthly: 210.43m),
            CompanyCar = new CompanyCarInput(Enabled: true, ListPrice: 45_000m, TaxableListPriceFactor: 1m, OneWayCommuteKm: 20m)
        };

        var withBonus = GermanCompensationCalculator.Calculate(profile);
        var noBonus = GermanCompensationCalculator.Calculate(profile with { AnnualBonus = 0m });
        var moreSalaries = GermanCompensationCalculator.Calculate(profile with { SalaryPaymentsPerYear = 14, AnnualGross = monthly * 14m });

        // A normal month must not move when only the bonus or the number of salary payments changes.
        Assert.Equal(withBonus.EstimatedCashNetMonthly, noBonus.EstimatedCashNetMonthly);
        Assert.Equal(withBonus.EstimatedCashNetMonthly, moreSalaries.EstimatedCashNetMonthly);

        // The yearly average, however, DOES move: the bonus and the extra salary raise the annual net.
        Assert.True(withBonus.EstimatedAverageCashNetMonthly > noBonus.EstimatedAverageCashNetMonthly);
        Assert.True(moreSalaries.EstimatedAverageCashNetMonthly > withBonus.EstimatedAverageCashNetMonthly);
    }

    [Fact]
    public void RegularMonthNet_ExcludesTheBonusThatTheYearlyAverageIncludes()
    {
        var result = GermanCompensationCalculator.Calculate(
            BasicProfile(42_120m) with { SalaryPaymentsPerYear = 13, AnnualBonus = 4_000m });

        // The normal month is taxed on the regular salary only (42.120 × 12/13 = 38.880 a year), so it is a
        // smaller, bonus-free figure. The yearly average spreads the 13th salary and the bonus over 12 months
        // and is therefore higher — the whole point of keeping the two numbers separate.
        Assert.True(result.EstimatedAverageCashNetMonthly > result.EstimatedCashNetMonthly);
        Assert.Equal(
            Math.Round(result.EstimatedCashNetAnnual / 12m, 2, MidpointRounding.AwayFromZero),
            result.EstimatedAverageCashNetMonthly);

        // The normal month must equal the net of a bonus-free, 12-payment year over twelve months.
        var regularOnly = GermanCompensationCalculator.Calculate(
            BasicProfile(38_880m) with { SalaryPaymentsPerYear = 12, AnnualBonus = 0m });
        Assert.Equal(regularOnly.EstimatedCashNetMonthly, result.EstimatedCashNetMonthly);
    }

    [Fact]
    public void SimpleSalary_RegularMonthEqualsAverageMonth()
    {
        var result = GermanCompensationCalculator.Calculate(BasicProfile(60_000m));

        // Twelve equal payments, no bonus: the normal month and the yearly average are the same value.
        Assert.Equal(result.EstimatedAverageCashNetMonthly, result.EstimatedCashNetMonthly);
        Assert.Equal(
            Math.Round(result.EstimatedCashNetAnnual / 12m, 2, MidpointRounding.AwayFromZero),
            result.EstimatedCashNetMonthly);
    }

    [Fact]
    public void OneOffTaxFreePayment_AddsToAnnualNetInFull_ButLeavesRegularMonthUnchanged()
    {
        var baseProfile = BasicProfile(42_000m);
        var withCorona = baseProfile with
        {
            OneOffPayments = new[]
            {
                new OneOffPaymentInput("Corona-Prämie", 500m, Month: 12, Taxable: false, SocialInsuranceLiable: false)
            }
        };

        var baseline = GermanCompensationCalculator.Calculate(baseProfile);
        var result = GermanCompensationCalculator.Calculate(withCorona);

        // A tax- and SV-free one-off reaches the yearly net in full…
        Assert.Equal(baseline.EstimatedCashNetAnnual + 500m, result.EstimatedCashNetAnnual);
        // …but a normal monthly payslip is unaffected.
        Assert.Equal(baseline.EstimatedCashNetMonthly, result.EstimatedCashNetMonthly);
    }

    [Fact]
    public void OneOffTaxablePayment_AddsLessThanItsGross_AndLeavesRegularMonthUnchanged()
    {
        var baseProfile = BasicProfile(42_000m);
        var withChristmasPay = baseProfile with
        {
            OneOffPayments = new[]
            {
                new OneOffPaymentInput("Weihnachtsgeld", 2_000m, Month: 11, Taxable: true, SocialInsuranceLiable: true)
            }
        };

        var baseline = GermanCompensationCalculator.Calculate(baseProfile);
        var result = GermanCompensationCalculator.Calculate(withChristmasPay);

        var netGain = result.EstimatedCashNetAnnual - baseline.EstimatedCashNetAnnual;
        Assert.True(netGain > 0m && netGain < 2_000m); // taxed and charged, so net gain is below the gross.
        Assert.Equal(baseline.EstimatedCashNetMonthly, result.EstimatedCashNetMonthly);
    }

    [Fact]
    public void OneOffPayment_TaxableButSvFree_IsTaxedWithoutSocialInsurance()
    {
        var baseProfile = BasicProfile(42_000m);
        var svFreeButTaxable = baseProfile with
        {
            OneOffPayments = new[]
            {
                new OneOffPaymentInput("SV-freier Zuschuss", 1_000m, Month: 6, Taxable: true, SocialInsuranceLiable: false)
            }
        };
        var fullyContributory = baseProfile with
        {
            OneOffPayments = new[]
            {
                new OneOffPaymentInput("Voll beitragspflichtig", 1_000m, Month: 6, Taxable: true, SocialInsuranceLiable: true)
            }
        };

        var baseline = GermanCompensationCalculator.Calculate(baseProfile);
        var svFree = GermanCompensationCalculator.Calculate(svFreeButTaxable);
        var contributory = GermanCompensationCalculator.Calculate(fullyContributory);

        var svFreeGain = svFree.EstimatedCashNetAnnual - baseline.EstimatedCashNetAnnual;
        var contributoryGain = contributory.EstimatedCashNetAnnual - baseline.EstimatedCashNetAnnual;

        // Taxable, so it nets less than its gross, but SV-free keeps more than a fully contributory payment.
        Assert.True(svFreeGain > 0m && svFreeGain < 1_000m);
        Assert.True(svFreeGain > contributoryGain);
        // An SV-free payment leaves social-insurance contributions untouched…
        Assert.Equal(baseline.SocialInsurance.TotalAnnual, svFree.SocialInsurance.TotalAnnual);
        // …and never touches a normal month.
        Assert.Equal(baseline.EstimatedCashNetMonthly, svFree.EstimatedCashNetMonthly);
    }

    [Fact]
    public void HistoricalAge_FromBirthDate_DrivesTheChildlessCareSurcharge()
    {
        // Born mid-2000: 20 in tax year 2020 (below 23 → no surcharge), 26 in 2026 (surcharge applies).
        var profile = BasicProfile(30_000m) with
        {
            ChildrenUnder25 = 0,
            ChildlessCareSurcharge = true,
            Age = null,
            BirthDate = new DateOnly(2000, 6, 1)
        };

        var young = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2020 });
        var older = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 });

        Assert.True(older.SocialInsurance.CareAnnual > young.SocialInsurance.CareAnnual);
    }

    // ---------------------------------------------------------------------------------------------------
    // Year-aware calculation (§32a tariff, contribution rates and ceilings of the snapshot's calendar year)
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TaxYearTable_CoversEveryYearFrom2018ToTheCurrentYear()
    {
        Assert.Equal(2018, TaxYearTable.FirstYear);
        Assert.Equal(GermanCompensationCalculator.CurrentTaxYear, TaxYearTable.LastYear);
        Assert.Equal(
            Enumerable.Range(2018, GermanCompensationCalculator.CurrentTaxYear - 2017).ToArray(),
            TaxYearTable.Years);
    }

    [Fact]
    public void TaxYearTable_ResolvesUnsetAndOutOfRangeYearsWithoutThrowing()
    {
        Assert.Equal(TaxYearTable.LastYear, TaxYearTable.Get(null).Year);
        Assert.Equal(TaxYearTable.LastYear, TaxYearTable.Get(2099).Year);
        Assert.Equal(TaxYearTable.FirstYear, TaxYearTable.Get(1999).Year);
        Assert.Equal(2019, TaxYearTable.Get(2019).Year);
    }

    [Fact]
    public void TaxYear2027_RowHasTheSvRechGrV2027Values()
    {
        var row = TaxYearTable.Get(2027);

        Assert.Equal(76_500m, row.HealthCareCeilingAnnual);
        Assert.Equal(106_200m, row.PensionCeilingAnnualWest);
        Assert.Equal(106_200m, row.PensionCeilingAnnualEast);
        Assert.Equal(53_452m, row.AverageEarningsAnnual);
        Assert.Equal(0.029m, row.AverageHealthAdditionalRate);
    }

    [Fact]
    public void TaxYear2025_AverageEarningsAreTheFinalValue()
    {
        Assert.Equal(49_147m, TaxYearTable.Get(2025).AverageEarningsAnnual);
    }

    [Theory]
    [InlineData(12_348)]
    [InlineData(30_000)]
    [InlineData(60_000)]
    [InlineData(100_000)]
    [InlineData(300_000)]
    public void IncomeTax2027_EqualsIncomeTax2026_BecauseTheTariffIsDeliberatelyUnchanged(int income)
    {
        Assert.Equal(
            GermanCompensationCalculator.IncomeTax(income, 2026),
            GermanCompensationCalculator.IncomeTax(income, 2027));
    }

    [Fact]
    public void HighEarner2027_PaysMoreHealthAndPensionThan2026_BecauseTheCeilingsRose()
    {
        var p = BasicProfile(108_000m);
        var y26 = GermanCompensationCalculator.Calculate(p with { TaxYear = 2026 });
        var y27 = GermanCompensationCalculator.Calculate(p with { TaxYear = 2027 });

        Assert.True(y27.SocialInsurance.PensionAnnual > y26.SocialInsurance.PensionAnnual);
        Assert.True(y27.SocialInsurance.HealthAnnual > y26.SocialInsurance.HealthAnnual);
    }

    [Fact]
    public void CurrentYearConstants_StayInSyncWithTheTaxYearTable()
    {
        var current = TaxYearTable.Get(GermanCompensationCalculator.CurrentTaxYear);

        Assert.Equal(GermanCompensationCalculator.HealthCareContributionCeiling, current.HealthCareCeilingAnnual);
        Assert.Equal(GermanCompensationCalculator.PensionUnemploymentContributionCeiling, current.PensionCeilingAnnualWest);
        Assert.Equal(GermanCompensationCalculator.BavTaxFreeLimit, current.BavTaxFreeLimit);
        Assert.Equal(GermanCompensationCalculator.BavSocialFreeLimit, current.BavSocialFreeLimit);
    }

    [Fact]
    public void ClassFiveThresholds_ReproduceThePublished2026Values()
    {
        // The BMF publishes W1/W2/W3 for §39b Abs. 2 Satz 7 EStG; they are derived from the year's §32a tariff
        // here instead of being tabulated a second time. For 2026 the derivation must hit them exactly.
        var tariff = TaxYearTable.Get(2026).IncomeTax;

        Assert.Equal(14_071m, tariff.ClassFiveW1);
        Assert.Equal(34_939m, tariff.ClassFiveW2);
        Assert.Equal(222_260m, tariff.ClassFiveW3);
    }

    [Theory]
    // §32a EStG proportional ("42 %") zone: 0,42 × 60.000 − Subtrahend of the respective year. These are the
    // statutory amounts an official Einkommensteuer table shows for a taxable income of 60.000 €.
    [InlineData(2018, 16_578)]
    [InlineData(2019, 16_419)]
    [InlineData(2020, 16_236)]
    [InlineData(2021, 16_063)]
    [InlineData(2022, 15_863)]
    public void IncomeTax_MatchesTheStatutoryTariffOfTheYear(int year, double expected)
    {
        Assert.Equal((decimal)expected, GermanCompensationCalculator.IncomeTax(60_000m, year));
    }

    [Theory]
    [InlineData(2018, 9_000)]
    [InlineData(2019, 9_168)]
    [InlineData(2020, 9_408)]
    [InlineData(2021, 9_744)]
    [InlineData(2022, 10_347)]
    [InlineData(2023, 10_908)]
    [InlineData(2024, 11_784)]
    [InlineData(2025, 12_096)]
    [InlineData(2026, 12_348)]
    public void Grundfreibetrag_IsTaxFreeAndTheNextEuroIsTaxed(int year, int basicAllowance)
    {
        Assert.Equal(0m, GermanCompensationCalculator.IncomeTax(basicAllowance, year));
        // The tax is floored to the full euro (DECISIONS 24): the first euro of tax starts 8 euros above the
        // allowance ((factor y + 1.400) y >= 1 at y = 0,0008), so the next euro alone is still 0.
        Assert.Equal(0m, GermanCompensationCalculator.IncomeTax(basicAllowance + 1m, year));
        Assert.True(GermanCompensationCalculator.IncomeTax(basicAllowance + 8m, year) > 0m);
    }

    [Fact]
    public void IncomeTaxTariff_IsContinuousAtEveryZoneBoundary_ForEveryYear()
    {
        // A typo in any coefficient of any year shows up as a jump at a zone boundary, so this pins the whole
        // seeded table at once. The statute itself rounds its constants, hence the small tolerances.
        foreach (var year in TaxYearTable.Years)
        {
            var t = TaxYearTable.Get(year).IncomeTax;

            // the tariff rounds down to the full euro, so a boundary can differ from the unrounded constant by < 1 EUR
            Assert.InRange(Math.Abs(t.Tax(t.Zone2Upper) - t.Zone3Base), 0m, 1.20m);
            Assert.InRange(
                Math.Abs(t.Tax(t.Zone3Upper) - (t.Zone4Rate * t.Zone3Upper - t.Zone4Subtrahend)),
                0m, 3m);
            Assert.InRange(
                Math.Abs((t.Zone4Rate * t.Zone4Upper - t.Zone4Subtrahend)
                    - (t.Zone5Rate * t.Zone4Upper - t.Zone5Subtrahend)),
                0m, 0.01m);
        }
    }

    [Fact]
    public void SameGross_YieldsADifferentNetIn2019ThanIn2025()
    {
        var profile = BasicProfile(60_000m);
        var in2019 = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2019 });
        var in2025 = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2025 });

        Assert.NotEqual(in2019.EstimatedCashNetAnnual, in2025.EstimatedCashNetAnnual);
        // 2019 taxed the same nominal income far harder (Grundfreibetrag 9.168 € vs 12.096 €, and the
        // Vorsorgepauschale only recognised 76 % of the pension contribution), and it still charged
        // Solidaritätszuschlag, which the 2021 Freigrenze reform removed for this income.
        Assert.True(in2019.Taxes.EstimatedIncomeTaxAnnual > in2025.Taxes.EstimatedIncomeTaxAnnual);
        Assert.True(in2019.Taxes.EstimatedSolidaritySurchargeAnnual > 0m);
        Assert.Equal(0m, in2025.Taxes.EstimatedSolidaritySurchargeAnnual);
        // Contributions moved the other way: rates and ceilings both rose.
        Assert.True(in2025.SocialInsurance.TotalAnnual > in2019.SocialInsurance.TotalAnnual);
        Assert.True(in2025.EstimatedCashNetAnnual > in2019.EstimatedCashNetAnnual);

        Assert.Equal(2019, in2019.Assumptions.TaxYear);
        Assert.Equal(2025, in2025.Assumptions.TaxYear);
    }

    [Theory]
    // Pinned so a historical snapshot can never silently move when a new tax year is seeded.
    // values after the full-euro floor of §32a (DECISIONS 24); before: 2018 34_802.43, 2019 35_477.03, 2023 37_108.91, 2026 37_798.27
    [InlineData(2018, 34_803.33, 12_573.23)]
    [InlineData(2019, 35_477.57, 11_924.74)]
    [InlineData(2023, 37_109.67, 12_614.33)]
    [InlineData(2026, 37_799.00, 12_690.00)]
    public void HistoricalSnapshot_StaysPinnedToItsOwnYear(int year, double expectedNet, double expectedSocial)
    {
        var result = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with { TaxYear = year });

        Assert.Equal((decimal)expectedNet, result.EstimatedCashNetAnnual);
        // Employee contributions are the exactly reproducible part: 2018 still put the full Zusatzbeitrag on the
        // employee, and every year has its own rates and Beitragsbemessungsgrenzen.
        Assert.Equal((decimal)expectedSocial, result.SocialInsurance.TotalAnnual);
    }

    [Fact]
    public void UnsetTaxYear_UsesTheNewestSeededYear()
    {
        var withoutYear = GermanCompensationCalculator.Calculate(BasicProfile(60_000m));
        var currentYear = GermanCompensationCalculator.Calculate(
            BasicProfile(60_000m) with { TaxYear = GermanCompensationCalculator.CurrentTaxYear });

        Assert.Equal(currentYear.EstimatedCashNetAnnual, withoutYear.EstimatedCashNetAnnual);
        Assert.Equal(GermanCompensationCalculator.CurrentTaxYear, withoutYear.Assumptions.TaxYear);
    }

    [Fact]
    public void BavLimits_FollowThePensionCeilingOfTheYear()
    {
        // §3 Nr. 63 EStG (8 %) and §1 SvEV (4 %) of the west pension ceiling: 80.400 € in 2019, 101.400 € in 2026, 106.200 € in 2027.
        Assert.Equal(6_432m, TaxYearTable.Get(2019).BavTaxFreeLimit);
        Assert.Equal(3_216m, TaxYearTable.Get(2019).BavSocialFreeLimit);
        Assert.Equal(8_112m, TaxYearTable.Get(2026).BavTaxFreeLimit);
        Assert.Equal(4_056m, TaxYearTable.Get(2026).BavSocialFreeLimit);
        Assert.Equal(8_496m, TaxYearTable.Get(2027).BavTaxFreeLimit);
        Assert.Equal(4_248m, TaxYearTable.Get(2027).BavSocialFreeLimit);

        var bav = new OccupationalPensionInput(EmployeeContributionMonthly: 700m);
        var in2019 = GermanCompensationCalculator.Calculate(
            BasicProfile(80_000m) with { TaxYear = 2019, OccupationalPension = bav });
        var in2026 = GermanCompensationCalculator.Calculate(
            BasicProfile(80_000m) with { TaxYear = 2026, OccupationalPension = bav });

        Assert.Equal(6_432m, in2019.OccupationalPension.TaxExemptEmployeeContributionAnnual);
        Assert.Equal(8_112m, in2026.OccupationalPension.TaxExemptEmployeeContributionAnnual);
    }

    [Fact]
    public void PensionCeiling_UsedTheEastRechtskreisBeforeItWasUnifiedIn2025()
    {
        Assert.Equal(80_400m, TaxYearTable.Get(2019).PensionCeilingAnnual("BW"));
        Assert.Equal(73_800m, TaxYearTable.Get(2019).PensionCeilingAnnual("SN"));
        Assert.Equal(96_600m, TaxYearTable.Get(2025).PensionCeilingAnnual("BW"));
        Assert.Equal(96_600m, TaxYearTable.Get(2025).PensionCeilingAnnual("SN"));

        var west = GermanCompensationCalculator.Calculate(BasicProfile(90_000m) with { TaxYear = 2019, StateCode = "BW" });
        var east = GermanCompensationCalculator.Calculate(BasicProfile(90_000m) with { TaxYear = 2019, StateCode = "TH" });

        Assert.True(east.SocialInsurance.PensionAnnual < west.SocialInsurance.PensionAnnual);
    }

    [Fact]
    public void CareInsurance_UsesTheChildDiscountOnlyFromTheYearItWasIntroduced()
    {
        // The per-child discounts (−0,25 points per child from the 2nd to the 5th) came in on 1.7.2023.
        var manyChildren = BasicProfile(50_000m) with { ChildrenUnder25 = 4, ChildlessCareSurcharge = false };
        var oneChild = manyChildren with { ChildrenUnder25 = 1 };

        var in2022 = GermanCompensationCalculator.Calculate(manyChildren with { TaxYear = 2022 });
        var in2022OneChild = GermanCompensationCalculator.Calculate(oneChild with { TaxYear = 2022 });
        var in2024 = GermanCompensationCalculator.Calculate(manyChildren with { TaxYear = 2024 });
        var in2024OneChild = GermanCompensationCalculator.Calculate(oneChild with { TaxYear = 2024 });

        Assert.Equal(in2022OneChild.SocialInsurance.CareAnnual, in2022.SocialInsurance.CareAnnual);
        Assert.True(in2024.SocialInsurance.CareAnnual < in2024OneChild.SocialInsurance.CareAnnual);
    }

    [Fact]
    public void HealthZusatzbeitrag_WasEmployeeOnlyIn2018AndSharedFrom2019()
    {
        var profile = BasicProfile(40_000m) with { HealthInsuranceAdditionalRatePercent = 1.0m };
        var in2018 = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2018 });
        var in2019 = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2019 });

        // 40.000 € stays below both KV ceilings, so only the split changed: 7,3 % + 1,0 % vs 7,3 % + 0,5 %
        // for the employee, and the mirror image for the employer.
        Assert.Equal(40_000m * 0.083m, in2018.SocialInsurance.HealthAnnual);
        Assert.Equal(40_000m * 0.073m, in2018.SocialInsurance.EmployerHealthAnnual);
        Assert.Equal(40_000m * 0.078m, in2019.SocialInsurance.HealthAnnual);
        Assert.Equal(in2019.SocialInsurance.HealthAnnual, in2019.SocialInsurance.EmployerHealthAnnual);
    }

    [Fact]
    public void RegularMonthNet_StaysIndependentOfBonusAndSalaryCount_InAHistoricalYear()
    {
        const decimal monthly = 3_240m;
        var profile = BasicProfile(monthly * 13m) with
        {
            TaxYear = 2019,
            SalaryPaymentsPerYear = 13,
            AnnualBonus = 4_000m,
            OccupationalPension = new OccupationalPensionInput(EmployeeContributionMonthly: 210.43m)
        };

        var withBonus = GermanCompensationCalculator.Calculate(profile);
        var noBonus = GermanCompensationCalculator.Calculate(profile with { AnnualBonus = 0m });
        var moreSalaries = GermanCompensationCalculator.Calculate(
            profile with { SalaryPaymentsPerYear = 14, AnnualGross = monthly * 14m });

        Assert.Equal(withBonus.EstimatedCashNetMonthly, noBonus.EstimatedCashNetMonthly);
        Assert.Equal(withBonus.EstimatedCashNetMonthly, moreSalaries.EstimatedCashNetMonthly);
        Assert.True(withBonus.EstimatedAverageCashNetMonthly > noBonus.EstimatedAverageCashNetMonthly);

        // …and the historical year is genuinely a different calculation, not the current one.
        var today = GermanCompensationCalculator.Calculate(profile with { TaxYear = null });
        Assert.NotEqual(today.EstimatedCashNetMonthly, withBonus.EstimatedCashNetMonthly);
    }

    [Fact]
    public void Inflation_CoversTwentyEighteenAndClampsOnlyBeforeIt()
    {
        Assert.Equal(2018, InflationIndex.EarliestYear);
        Assert.Equal(98.1m, InflationIndex.GetIndex(new DateOnly(2018, 12, 31)));
        Assert.Equal(99.5m, InflationIndex.GetIndex(new DateOnly(2019, 12, 31)));
        Assert.Equal(100.0m, InflationIndex.GetIndex(new DateOnly(2020, 12, 31)));
        // Anything before the first published year falls back to it instead of to 2020.
        Assert.Equal(98.1m, InflationIndex.GetIndex(new DateOnly(2015, 6, 30)));

        // 2018 → 2026 is roughly +28 % cumulative German CPI, so an old salary needs a clearly larger figure now.
        var adjusted = InflationIndex.AdjustForPurchasingPower(
            30_000m, new DateOnly(2018, 12, 31), new DateOnly(2026, 7, 31));
        Assert.InRange(adjusted, 38_000m, 38_800m);
    }

    [Fact]
    public void UnsetHealthAdditionalRate_UsesTheTaxYearsAverageNotTodays()
    {
        // The average Zusatzbeitrag nearly tripled between 2018 (1,0 %) and 2026 (2,9 %). A snapshot that
        // does not name a fund rate must use its own year's average, or every historical net is too low.
        var profile = BasicProfile(40_000m) with { HealthInsuranceAdditionalRatePercent = null };

        var old = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2018 });
        var pinnedToTodaysRate = GermanCompensationCalculator.Calculate(
            profile with { TaxYear = 2018, HealthInsuranceAdditionalRatePercent = 2.9m });

        // 2018 carried the Zusatzbeitrag employee-only, so a 1,0 % year is markedly cheaper than 2,9 %.
        Assert.True(
            old.SocialInsurance.HealthAnnual < pinnedToTodaysRate.SocialInsurance.HealthAnnual,
            "the 2018 average (1,0 %) must cost the employee less than today's 2,9 %");

        // An explicitly named rate still wins over the year's average.
        var named = GermanCompensationCalculator.Calculate(
            profile with { TaxYear = 2018, HealthInsuranceAdditionalRatePercent = 0m });
        Assert.True(named.SocialInsurance.HealthAnnual < old.SocialInsurance.HealthAnnual);

        // For the current year the fallback is a no-op: the seeded average IS 2,9 %.
        var current = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 });
        var currentPinned = GermanCompensationCalculator.Calculate(
            profile with { TaxYear = 2026, HealthInsuranceAdditionalRatePercent = 2.9m });
        Assert.Equal(currentPinned.EstimatedCashNetAnnual, current.EstimatedCashNetAnnual);
    }

    // ---------------------------------------------------------------------------------------------------
    // Beschäftigungszeitraum: a calendar year that the employment only partly covers
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Apprenticeship_StartingInSeptember_PaysFourMonthsNotTwelveOrThirteen()
    {
        // The real case: the Ausbildung starts on 01.09.2020, so 2020 has four payslips — not twelve, and not
        // thirteen just because the contract promises a 13th salary.
        var apprenticeship = BasicProfile(12_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 9, 1)
        };

        var partialYear = GermanCompensationCalculator.Calculate(apprenticeship);
        var asIfFullYear = GermanCompensationCalculator.Calculate(apprenticeship with { EmploymentStart = null });

        Assert.Equal(4m, partialYear.MonthsEmployedInYear);
        Assert.Equal(4m, partialYear.SalaryPaymentsInYear);
        Assert.NotEqual(12m, partialYear.SalaryPaymentsInYear);
        Assert.NotEqual(13m, partialYear.SalaryPaymentsInYear);
        Assert.Equal(4_000m, partialYear.CashGrossAnnual);

        // The contractual salary LEVEL is unchanged — only the year's figures shrink.
        Assert.Equal(12_000m, partialYear.ContractualGrossAnnual);
        Assert.Equal(12_000m, asIfFullYear.CashGrossAnnual);
        Assert.Equal(12m, asIfFullYear.MonthsEmployedInYear);
        Assert.InRange(partialYear.EstimatedCashNetAnnual, asIfFullYear.EstimatedCashNetAnnual / 3m - 0.05m,
            asIfFullYear.EstimatedCashNetAnnual / 3m + 0.05m);

        // A 13th salary is pro-rated with the months worked, it is not paid out whole for a third of a year.
        var withThirteenth = GermanCompensationCalculator.Calculate(
            apprenticeship with { SalaryPaymentsPerYear = 13 });
        Assert.Equal(4.33m, withThirteenth.SalaryPaymentsInYear);
    }

    [Fact]
    public void PartialYearIncomeTax_UsesMonthlyAnnualisation_NotTheTaxOnThePartYearTotal()
    {
        // This is the German wage-tax subtlety of a partial year. Each of the four payslips is taxed on an
        // ANNUALISED basis (§39b Abs. 2 EStG: the month's pay × 12), so the year withholds exactly a third of
        // a full year's Lohnsteuer at that salary.
        var partial = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 9, 1)
        });
        var fullYear = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with { TaxYear = 2020 });

        Assert.InRange(
            partial.Taxes.EstimatedIncomeTaxAnnual,
            fullYear.Taxes.EstimatedIncomeTaxAnnual / 3m - 0.05m,
            fullYear.Taxes.EstimatedIncomeTaxAnnual / 3m + 0.05m);
        Assert.True(partial.Taxes.EstimatedIncomeTaxAnnual > 0m);

        // …and it is decidedly NOT the tax on the 10.000 € the year actually paid: as an annual income that
        // stays under the Grundfreibetrag and costs nothing. That gap is the refund the Einkommensteuer-
        // erklärung produces, which this payslip-based calculator deliberately does not anticipate.
        var taxedAsAnnualIncome = GermanCompensationCalculator.Calculate(BasicProfile(10_000m) with { TaxYear = 2020 });
        Assert.Equal(0m, taxedAsAnnualIncome.Taxes.EstimatedIncomeTaxAnnual);
        Assert.True(partial.Taxes.EstimatedIncomeTaxAnnual > taxedAsAnnualIncome.Taxes.EstimatedIncomeTaxAnnual);
    }

    [Fact]
    public void MidYearExit_ChargesOnlyTheMonthsWorked()
    {
        var leftInJune = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentEnd = new DateOnly(2020, 6, 30)
        });

        Assert.Equal(6m, leftInJune.MonthsEmployedInYear);
        Assert.Equal(6m, leftInJune.SalaryPaymentsInYear);
        Assert.Equal(15_000m, leftInJune.CashGrossAnnual);

        // A start and an end in the same year describe a window, not two independent rules.
        var window = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 4, 1),
            EmploymentEnd = new DateOnly(2020, 9, 30)
        });
        Assert.Equal(6m, window.MonthsEmployedInYear);
        Assert.Equal(leftInJune.EstimatedCashNetAnnual, window.EstimatedCashNetAnnual);
    }

    [Fact]
    public void MidMonthStart_CountsTheThirtyDayPayrollMonthFraction()
    {
        // 2020 is a leap year and September has 30 days; German payroll counts 30 SV-Tage per month, so
        // entering on the 16th is half a September.
        var midMonth = GermanCompensationCalculator.Calculate(BasicProfile(24_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 9, 16)
        });

        Assert.Equal(3.5m, midMonth.MonthsEmployedInYear);
        Assert.Equal(7_000m, midMonth.CashGrossAnnual);
    }

    [Fact]
    public void FullYearEmploymentPeriod_IsIdenticalToNoPeriodAtAll()
    {
        // The whole safety net for historical snapshots: carrying a period that happens to cover the year must
        // not move a single figure, so a stored snapshot can only ever change if its period is really partial.
        var profile = BasicProfile(54_000m) with
        {
            TaxYear = 2020,
            SalaryPaymentsPerYear = 13,
            AnnualBonus = 3_000m,
            OccupationalPension = new OccupationalPensionInput(EmployeeContributionMonthly: 150m, EmployerContributionMonthly: 50m),
            CompanyCar = new CompanyCarInput(
                Enabled: true, ListPrice: 40_000m, TaxableListPriceFactor: 1m,
                OneWayCommuteKm: 20m, EmployerCostMonthly: 500m, PrivateAlternativeCostMonthly: 450m),
            Benefits = new[] { new CompensationBenefitInput("Deutschlandticket", 49m, 49m, 49m) },
            OneOffPayments = new[] { new OneOffPaymentInput("Weihnachtsgeld", 1_500m, Month: 11) }
        };

        var noPeriod = GermanCompensationCalculator.Calculate(profile);
        var fullYearPeriod = GermanCompensationCalculator.Calculate(profile with
        {
            EmploymentStart = new DateOnly(2020, 1, 1),
            EmploymentEnd = new DateOnly(2020, 12, 31)
        });
        var openEndedFromJanuary = GermanCompensationCalculator.Calculate(profile with
        {
            EmploymentStart = new DateOnly(2020, 1, 1)
        });
        var startedInAnEarlierYear = GermanCompensationCalculator.Calculate(profile with
        {
            EmploymentStart = new DateOnly(2018, 3, 15)
        });

        Assert.Equal(12m, noPeriod.MonthsEmployedInYear);
        Assert.Equal(Serialize(noPeriod), Serialize(fullYearPeriod));
        Assert.Equal(Serialize(noPeriod), Serialize(openEndedFromJanuary));
        Assert.Equal(Serialize(noPeriod), Serialize(startedInAnEarlierYear));
    }

    [Fact]
    public void RegularMonthNet_IsIndependentOfTheEmploymentPeriod()
    {
        var profile = BasicProfile(42_000m) with
        {
            TaxYear = 2020,
            SalaryPaymentsPerYear = 13,
            AnnualBonus = 2_000m,
            OccupationalPension = new OccupationalPensionInput(EmployeeContributionMonthly: 100m)
        };

        var fullYear = GermanCompensationCalculator.Calculate(profile);
        var fromSeptember = GermanCompensationCalculator.Calculate(
            profile with { EmploymentStart = new DateOnly(2020, 9, 1) });
        var untilMarch = GermanCompensationCalculator.Calculate(
            profile with { EmploymentEnd = new DateOnly(2020, 3, 31) });

        // A normal payslip is a normal payslip whether the year had three, four or twelve of them.
        Assert.Equal(fullYear.EstimatedCashNetMonthly, fromSeptember.EstimatedCashNetMonthly);
        Assert.Equal(fullYear.EstimatedCashNetMonthly, untilMarch.EstimatedCashNetMonthly);
        // The year's figures, on the other hand, do shrink.
        Assert.True(fromSeptember.EstimatedCashNetAnnual < fullYear.EstimatedCashNetAnnual);
        Assert.True(untilMarch.EstimatedCashNetAnnual < fromSeptember.EstimatedCashNetAnnual);
    }

    [Fact]
    public void AverageMonthlyNet_DividesByTheMonthsEmployed_NotByTwelve()
    {
        var partial = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 9, 1)
        });

        Assert.Equal(
            Math.Round(partial.EstimatedCashNetAnnual / 4m, 2, MidpointRounding.AwayFromZero),
            partial.EstimatedAverageCashNetMonthly);
        Assert.NotEqual(
            Math.Round(partial.EstimatedCashNetAnnual / 12m, 2, MidpointRounding.AwayFromZero),
            partial.EstimatedAverageCashNetMonthly);
        // Twelve equal payments and no bonus: the four employed months average out to an ordinary payslip.
        Assert.InRange(
            partial.EstimatedAverageCashNetMonthly,
            partial.EstimatedCashNetMonthly - 0.05m,
            partial.EstimatedCashNetMonthly + 0.05m);
    }

    [Fact]
    public void OneOffPayment_StaysWholeInAPartialYear_AndOutOfTheRegularMonth()
    {
        var partial = BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2020, 9, 1)
        };
        var withCorona = partial with
        {
            OneOffPayments = new[]
            {
                new OneOffPaymentInput("Corona-Prämie", 500m, Month: 12, Taxable: false, SocialInsuranceLiable: false)
            }
        };
        var withChristmasPay = partial with
        {
            OneOffPayments = new[] { new OneOffPaymentInput("Weihnachtsgeld", 1_000m, Month: 11) }
        };

        var baseline = GermanCompensationCalculator.Calculate(partial);
        var corona = GermanCompensationCalculator.Calculate(withCorona);
        var christmas = GermanCompensationCalculator.Calculate(withChristmasPay);

        // A one-off is an amount for the year, so it is NOT pro-rated with the employment period.
        Assert.Equal(baseline.EstimatedCashNetAnnual + 500m, corona.EstimatedCashNetAnnual);
        var christmasGain = christmas.EstimatedCashNetAnnual - baseline.EstimatedCashNetAnnual;
        Assert.True(christmasGain > 0m && christmasGain < 1_000m);
        // …and it still never reaches a normal payslip.
        Assert.Equal(baseline.EstimatedCashNetMonthly, corona.EstimatedCashNetMonthly);
        Assert.Equal(baseline.EstimatedCashNetMonthly, christmas.EstimatedCashNetMonthly);
    }

    [Fact]
    public void EmploymentPeriodOutsideTheYear_LeavesTheYearEmptyButKeepsTheContract()
    {
        var notYetHired = GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            TaxYear = 2020,
            EmploymentStart = new DateOnly(2021, 1, 1)
        });

        Assert.Equal(0m, notYetHired.MonthsEmployedInYear);
        Assert.Equal(0m, notYetHired.SalaryPaymentsInYear);
        Assert.Equal(0m, notYetHired.CashGrossAnnual);
        Assert.Equal(0m, notYetHired.EstimatedCashNetAnnual);
        Assert.Equal(0m, notYetHired.EstimatedAverageCashNetMonthly);
        Assert.Equal(0m, notYetHired.SocialInsurance.TotalAnnual);
        Assert.Equal(0m, notYetHired.Taxes.EstimatedIncomeTaxAnnual);
        Assert.Equal(0m, notYetHired.EffectiveNetValuePerWorkingHour);
        // The contract itself is still described, and a normal payslip under it is still computable.
        Assert.Equal(30_000m, notYetHired.ContractualGrossAnnual);
        Assert.True(notYetHired.EstimatedCashNetMonthly > 0m);
    }

    [Fact]
    public void EmploymentEndBeforeStart_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => GermanCompensationCalculator.Calculate(BasicProfile(30_000m) with
        {
            EmploymentStart = new DateOnly(2020, 9, 1),
            EmploymentEnd = new DateOnly(2020, 3, 31)
        }));
    }

    private static string Serialize(CompensationCalculationResult result) =>
        System.Text.Json.JsonSerializer.Serialize(result);

    // Finding 1 (engine tax review 2026-12-13). §3 Abs. 3 SolzG 1995 as changed by Art. 3 SteFeG (BGBl. 2024 I Nr. 449,
    // BT-Drs. 20/12778): Freigrenze 19.950 EUR for 2025 (20.350 EUR from 2026). Class I, 2025, BW, no church, childless,
    // Zusatzbeitrag 2,5 %, gross 90.000: taxable income 73.319, wage tax 19.882 (under 19.950) -> Soli 0.
    // Fails without the fix: the row held 19.450, so Soli was 0,119 * (19.882 - 19.450) = 51,42 EUR.
    [Fact]
    public void Soli2025_WageTaxBelow19950_IsExempt()
    {
        var profile = new CompensationProfileInput(
            Name: "Soli2025", AnnualGross: 90_000m, StateCode: "BW", TaxClass: 1, TaxYear: 2025,
            ChildlessCareSurcharge: true, HealthInsuranceAdditionalRatePercent: 2.5m);

        var tax = GermanCompensationCalculator.WageTax(90_000m, profile);

        // The engine keeps the cents of the Vorsorgepauschale (73.319,03); the tariff uses the full euro below it.
        // Whether the PAP rounds the Vorsorgepauschale up to the full euro is an open follow-up (docs/STATE.md).
        Assert.Equal(73_319m, Math.Floor(tax.EstimatedTaxableIncomeAnnual));
        Assert.InRange(tax.EstimatedIncomeTaxAnnual, 19_882m, 19_882.06m);
        Assert.Equal(0m, tax.EstimatedSolidaritySurchargeAnnual);
    }

    // Finding 4. §32a Abs. 1 Satz 6 EStG: "Der sich ergebende Steuerbetrag ist auf den nächsten vollen Euro-Betrag
    // abzurunden." 2026, 40.000: z = 2,2201, (173,10 z + 2.397) z + 1.034,87 = 7.209,63 -> 7.209.
    // Fails without the fix: the tariff rounded to cents and returned 7.209,63 and 30.864,37.
    [Theory]
    [InlineData(40_000, 7_209)]
    [InlineData(100_000, 30_864)]
    public void IncomeTax_IsRoundedDownToTheFullEuro(int income, int expected)
    {
        Assert.Equal((decimal)expected, GermanCompensationCalculator.IncomeTax(income, 2026));
    }

    // Finding 5. §39b Abs. 2 Satz 5 Nr. 2 EStG: Sonderausgaben-Pauschbetrag "(§ 10c Satz 1)" in classes I to V, i.e. 36 EUR;
    // the doubling of §10c Satz 2 is not named. Same profile in class I and III -> the same taxable income.
    // Fails without the fix: class III deducted 72 EUR, so its taxable income was 36 EUR lower.
    [Fact]
    public void ClassIii_UsesTheSingleSpecialExpenseLumpSum()
    {
        var one = GermanCompensationCalculator.WageTax(60_000m, BasicProfile(60_000m) with { TaxClass = 1, TaxYear = 2026 });
        var three = GermanCompensationCalculator.WageTax(60_000m, BasicProfile(60_000m) with { TaxClass = 3, TaxYear = 2026 });

        Assert.Equal(one.EstimatedTaxableIncomeAnnual, three.EstimatedTaxableIncomeAnnual);
    }

    // Finding 3. §51a Abs. 2a EStG / PAP MZTABFB: class IV takes half of the 2026 allowance (9.756 / 2 = 4.878) per
    // child unit, classes V and VI none. 2026, NW (9 %), class IV, units 1,0: church tax = 9 % x tax(taxable - 4.878);
    // for taxable income 60.000 that is 9 % x tax(55.122) = 9 % x 12.392 = 1.115,28 (the church base is the tax after the allowance).
    // Fails without the fix: the full 9.756 was deducted (tax(50.244) = 10.634), church tax 957,06 for 60.000.
    [Fact]
    public void ChildAllowanceUnits_ClassIv_DeductsHalfTheAllowanceForChurchTax()
    {
        var profile = BasicProfile(60_000m) with
        {
            TaxClass = 4, StateCode = "NW", ChurchTax = true, ChildAllowanceUnits = 1.0m, TaxYear = 2026
        };

        var tax = GermanCompensationCalculator.WageTax(60_000m, profile);

        var expected = Math.Round(
            0.09m * GermanCompensationCalculator.IncomeTax(tax.EstimatedTaxableIncomeAnnual - 4_878m, 2026),
            2, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, tax.EstimatedChurchTaxAnnual);
    }

    // Finding 3, class V: no child allowance at all, so the church tax is 9 % of the wage tax itself.
    // Fails without the fix: units 1,0 deducted 9.756 from the base of the church tax.
    [Fact]
    public void ChildAllowanceUnits_ClassV_DeductsNothing()
    {
        var profile = BasicProfile(60_000m) with
        {
            TaxClass = 5, StateCode = "NW", ChurchTax = true, ChildAllowanceUnits = 1.0m, TaxYear = 2026
        };

        var tax = GermanCompensationCalculator.WageTax(60_000m, profile);

        Assert.Equal(
            Math.Round(0.09m * tax.EstimatedIncomeTaxAnnual, 2, MidpointRounding.AwayFromZero),
            tax.EstimatedChurchTaxAnnual);
    }

    // Finding 2. §3 Nr. 63 EStG (8 %) and §1 Abs. 1 Nr. 9 SvEV (4 %) cover employer plus employee contributions, the
    // employer's first. 2027 ceiling 106.200: limits 8.496 / 4.248. Employer 400 + employee 400 per month = 4.800 each:
    // employee tax-free 8.496 - 4.800 = 3.696; employee SV-free max(0, 4.248 - 4.800) = 0; the employer's part
    // 4.800 - 4.248 = 552 is SV-liable. SV base 60.000 + 552 = 60.552, pension 9,3 % = 5.631,34.
    // Fails without the fix: the employee's 4.248 counted as SV-free (base 55.752, pension 5.184,94).
    [Fact]
    public void Bav_LimitsCoverTheEmployersContributionFirst()
    {
        var profile = BasicProfile(60_000m) with
        {
            TaxYear = 2027,
            OccupationalPension = new OccupationalPensionInput(
                EmployeeContributionMonthly: 400m, EmployerContributionMonthly: 400m)
        };

        var result = GermanCompensationCalculator.Calculate(profile);

        Assert.Equal(3_696m, result.OccupationalPension.TaxExemptEmployeeContributionAnnual);
        Assert.Equal(0m, result.OccupationalPension.SocialInsuranceExemptEmployeeContributionAnnual);
        Assert.Equal(5_631.34m, result.SocialInsurance.PensionAnnual);
    }

    // Finding 7. The 2027 row keeps the 2026 tariff on purpose (DECISIONS 15), so its source text must say PAP 2026.
    // Fails without the fix: the text was built from the row's year and printed "BMF PAP 2027 / EStG §32a 2027".
    [Theory]
    [InlineData(2027, "PAP 2026")]
    [InlineData(2026, "PAP 2026")]
    [InlineData(2025, "PAP 2025")]
    public void TaxSource_NamesTheYearOfTheTariffReallyUsed(int taxYear, string expected)
    {
        var result = GermanCompensationCalculator.Calculate(BasicProfile(60_000m) with { TaxYear = taxYear });

        Assert.Contains(expected, result.Assumptions.TaxSource);
        if (taxYear == 2027) Assert.DoesNotContain("PAP 2027", result.Assumptions.TaxSource);
    }

    private static CompensationProfileInput LowWage(int year, decimal additionalPercent) => new(
        Name: "LowWage", AnnualGross: 17_000m, StateCode: "BW", TaxClass: 1, TaxYear: year,
        ChildlessCareSurcharge: true, HealthInsuranceAdditionalRatePercent: additionalPercent);

    // Finding 10, up to 2025. Mindestvorsorgepauschale: min(12 % of 17.000 = 2.040, 1.900) = 1.900 for health and care.
    // 2025, class I, childless, Zusatzbeitrag 2,5 %: KV+PV 17.000 x (0,0825 + 0,024) = 1.810,50 < 1.900, RV 17.000 x 9,3 % = 1.581.
    // Taxable income 17.000 - 1.230 - 36 - 1.581 - 1.900 = 12.253. Fails without the fix: 12.342,50.
    [Fact]
    public void Vorsorgepauschale2025_LowWageGetsTheMinimum()
    {
        var tax = GermanCompensationCalculator.WageTax(17_000m, LowWage(2025, 2.5m));

        Assert.Equal(12_253m, tax.EstimatedTaxableIncomeAnnual);
    }

    // Finding 10, from 2026 (§39b Abs. 2 Satz 5 Nr. 3 e): KV+PV 17.000 x (0,0845 + 0,024) = 1.844,50; the AV part
    // 17.000 x 1,3 % = 221 counts only up to 1.900 - 1.844,50 = 55,50 -> 1.900. Taxable income 12.253.
    // Fails without the fix: 12.308,50 (AV part not modelled).
    [Fact]
    public void Vorsorgepauschale2026_UnemploymentPartCountsUpToTheCap()
    {
        var tax = GermanCompensationCalculator.WageTax(17_000m, LowWage(2026, 2.9m));

        Assert.Equal(12_253m, tax.EstimatedTaxableIncomeAnnual);
    }

    // Finding 12: the cap is pinned by its value, not only by "a cap exists". Employee pension share 9,3 % of the
    // ceiling: 2027 106.200 x 0,093 = 9.876,60; 2026 101.400 x 0,093 = 9.430,20.
    [Theory]
    [InlineData(2027, 9_876.60)]
    [InlineData(2026, 9_430.20)]
    public void PensionContribution_IsCappedAtTheCeilingValueOfTheYear(int year, double expected)
    {
        var result = GermanCompensationCalculator.Calculate(BasicProfile(250_000m) with { TaxYear = year });

        Assert.Equal((decimal)expected, result.SocialInsurance.PensionAnnual);
    }

    private static CompensationProfileInput BasicProfile(decimal annualGross) => new(
        Name: "Current",
        AnnualGross: annualGross,
        StateCode: "BW",
        ChurchTax: false,
        ChildrenUnder25: 1,
        ChildlessCareSurcharge: false,
        HealthInsuranceAdditionalRatePercent: 2.9m);
}
