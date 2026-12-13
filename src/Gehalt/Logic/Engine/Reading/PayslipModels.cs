namespace Gehalt.Engine;

/// <summary>What the reading of a payslip text gives; every field may be missing, nothing is invented. <c>Period</c> is the last day of the month as FullWorth's parser gave it (the draft turns it into the first). Warnings are codes (<c>reading.*</c>).</summary>
public sealed record PayslipExtractionResult(
    DateOnly? Period,
    decimal? GrossPay,
    decimal? NetPay,
    decimal? Payout,
    decimal? WageTax,
    decimal? SolidaritySurcharge,
    decimal? ChurchTax,
    decimal? PensionInsurance,
    decimal? UnemploymentInsurance,
    decimal? HealthInsurance,
    decimal? CareInsurance,
    decimal? CompanyCarTaxableBenefit,
    decimal? BavEmployee,
    decimal? BavEmployer,
    decimal? Bonus,
    decimal ConfidencePercent,
    IReadOnlyList<string> DetectedLabels,
    IReadOnlyList<string> Warnings);

/// <summary>The figures of one payslip as the checks (<see cref="ContractReconciliation"/>, <see cref="NetChange"/>) take them. <c>Period</c> is any day of the month.</summary>
public sealed record PayslipFigures(
    DateOnly Period,
    decimal Gross,
    decimal Net = 0m,
    decimal Payout = 0m,
    decimal WageTax = 0m,
    decimal Solidarity = 0m,
    decimal ChurchTax = 0m,
    decimal PensionInsurance = 0m,
    decimal UnemploymentInsurance = 0m,
    decimal HealthInsurance = 0m,
    decimal CareInsurance = 0m,
    decimal CompanyCar = 0m,
    decimal BavEmployee = 0m,
    decimal BavEmployer = 0m,
    decimal Bonus = 0m);
