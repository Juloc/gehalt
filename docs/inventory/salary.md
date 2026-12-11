# Inventory: FullWorth's salary part (Compensation), read only (2026-12-11)

Found by a search agent. Paths are in the FullWorth repository. Front end: `src/FullWorth.Web/wwwroot/pages/compensation/` (21 files, about 3,800 lines; besides those in [../INVENTORY.md](../INVENTORY.md) also `page.js`, `entry.js`, `overview.js`, `extended.js`, `add-dialog.js`, `jobrad.js`, `benchmarks.js`, `negotiation-evidence.js`, `contract-chart.js`, `housing-costs.js`). `docs/COMPENSATION_ANALYZER.md` there is stale on two points (where `TaxYearParameters.cs` lives, a removed route). `Modules/Contracts` is fixed-cost contracts, not employment contracts.

## 1. Data model

Every table is per user and per space (`user_id`, `fullworth_space_id`). The `compensation_*` tables are made at run time (`CREATE TABLE IF NOT EXISTS`), no foreign keys.

| Table | Columns | One row is |
|---|---|---|
| `compensation_profiles` | PK (space, user), `payload` jsonb (`CompensationProfileInput`) | the person's current profile |
| `compensation_scenarios` | id, name, `payload` jsonb | a saved what-if (not in Gehalt 1.0) |
| `compensation_history` | id, `effective_date`, `sort_order`, `event_type`, title, note, `patch` jsonb (merge patch) | a dated change |
| `compensation_payslips` | id, `period` date, `payload` jsonb (`PayslipRecordWrite`) | a confirmed monthly payslip |
| `compensation_other_income` | `income_type`, label, `monthly_amount` numeric(14,2), `valid_from`/`valid_to`, `counts_toward_personal_income`, note | other regular income, never in the salary calculation |
| `CompensationDocumentImports` | kind payslip/contract, Paperless source, document id, checksum, url, title, status, attempts, error, extraction jsonb, file name, content type, storage path, encryption, confirmed id | one Paperless find |
| `EmploymentContractStates` | ValidFrom, Payload jsonb (`ContractStateWrite`) | a confirmed contract or addendum state |
| `HousingCostEntries` | kind, period, amount, note, Paperless id | not taken (SCOPE) |

- History event types (`CompensationHistoryStore.cs:15`): salary, tax, marriage, child, family, worktime, benefit, company-car, pension, insurance, job, other, combined.
- Payslip (`PayslipModels.cs`): Period, GrossPay, NetPay, Payout, WageTax, SolidaritySurcharge, ChurchTax, PensionInsurance, UnemploymentInsurance, HealthInsurance, CareInsurance, CompanyCarTaxableBenefit, BavEmployee, BavEmployer, Bonus, Note, Source. Extraction: the same amounts nullable, ConfidencePercent, DetectedLabels, Warnings.
- Contract (`ContractModels.cs`): ValidFrom, Kind (contract/addendum), GrossMonthly, Employer, WeeklyHours, VacationDays, CompanyCar, BavEmployerShare, NoticePeriod, Position, Extras [{Label, Value}], Note. The change log is computed (`ContractChangeLog.Build`); `ContractReconciliation.Reconcile` checks contract states against payslips and gives hints.
- Import status: pending, needs_review, confirmed or dismissed; failed after 3 attempts. The row stays so the same document is not found again.
- **Defects not to repeat:** a manual payslip is not checked for an existing period; the account purge deletes neither the `compensation_*` tables nor the imports.

## 2. Engine (`src/FullWorth.Compensation.Core`, no packages on purpose)

- `GermanCompensationCalculator`: `Calculate(CompensationProfileInput)` (:23), `Compare` (:149), `IncomeTax` (:163), `WageTax` (:176), `DetermineCompanyCarListPriceFactor` (:225), `CompanyCarTaxableBenefitAnnual` (:256). Also `JobRadCalculator.Compare`, `InflationIndex` (`Metadata`, `GetIndex`, `AdjustForPurchasingPower`, `Analyze`), `TaxYearTable` (`Get`, `Resolve`, `Years`).
- Tax years 2018 to 2026 in code (`TaxYearParameters.cs`, `TaxYearTable.Seed` from about :225), each with its legal source (§32a EStG / BMF PAP, SolzG, SVRechGrV, SGB V/VI/XI, Rentenwert). A year outside is clamped to the nearest; no year means 2026. **For Gehalt: 2027 must be added before the year starts, and a clamped year must be shown, never silent.**
- `FullWorth.Compensation.Wasm`: the engine in the browser for FullWorth's public landing page. Not taken (CODE-06: no build step).

## 3. Reading payslips and contracts (`PayslipExtraction.cs`, `ContractExtraction.cs`)

- PDF, JPG, PNG, WEBP, TIFF, BMP; at most 25 MB; batch up to 40 files.
- Text through command-line tools (`Documents/LocalTool.cs`), no package: `pdftotext` (used with at least 200 letters or digits), else `pdftoppm` 220 dpi and `tesseract -l deu+eng --psm 6`. Apt packages `tesseract-ocr`, `tesseract-ocr-deu`, `poppler-utils` in the image. Text Paperless already has is preferred. Temp files deleted afterwards. The pension part uses the same tools.
- AI through FullWorth's own bridge (`CodexStructurer.cs`, a JSON schema, 4 minutes, text cut at 24,000 characters). In Gehalt: HubAi through JulOS (AI-01).
- Regex fallback: `PayslipTextParser` (`PayslipExtraction.cs:104-270`), `ContractTextParser` (`ContractExtraction.cs:34`): worth taking with their tests.
- Files encrypted (AES-256-GCM per kind) on the pension volume. In Gehalt: base's file part.

## 4. Paperless (shared with receipts)

- `Modules/Paperless` and routes under `/api/purchases/receipt-imports/paperless`; presets of kind receipt, payslip, contract. One connection per space (base URL, encrypted token, default query); header `Authorization: Token …`.
- API: `api/documents/` (search), `/{id}/`, `/{id}/download/`, tags, document types, correspondents, storage paths, custom fields, `post_document/`.
- Suggested document types: `(lohn|gehalt|entgelt|verdienst)s?abrechnung` (`extended.js:194`), `arbeitsvertrag|anstellungsvertrag|vertragsnachtrag|vertragsänderung` (`contracts.js:21`).
- Workers: `DocumentImportWorker` (2 finds per run, 2 or 10 s apart), `PaperlessAutoImportWorker` (presets every 60 minutes).
- **Belege needs the same client: a part for the base (C-14).**

## 5. Price series and benchmarks

- `InflationIndex.cs`: Destatis consumer price index 2020=100 (Genesis table 61111), years 2018 to 2025, months 2026-01 to 2026-07. `InflationSeries.cs`: 10 Destatis monthly series 2022-01 to 2026-09. Updated by hand in code. No licence text in FullWorth; Destatis data is published under an open licence with attribution, to be confirmed before milestone 1.
- `salary-benchmarks-de.json` (171 KB): **curated estimates** from BA Entgeltatlas 2024, Destatis, BIBB and commercial sites (StepStone, Gehalt.de, Kununu); no licence; its own `verificationStatus` says the anchors do not hold against Entgeltatlas 2025. **Not usable as it is**; milestone 4 goes back to the owner with what is allowed.
- "Salary against prices" also read FullWorth's purchase price index and the housing costs; both are not in Gehalt.

## 6. Routes (`/api/compensation`)

Calculation POST `/calculate`, `/compare`, `/negotiation`, `/insights`, `/jobrad/compare`, GET `/inflation`, `/inflation/series`; profile GET/PUT `/profile`; scenarios; history GET/POST `/history`, PUT/DELETE `/history/{id}`, GET `/timeline`; other income GET `/other-income/types`, GET/POST, PUT/DELETE; benchmarks GET `/benchmarks`, `/series`, `/metadata`; payslips POST `/payslips/extract`, `/extract-batch`, GET/POST `/payslips`, PUT/DELETE `/payslips/{id}`; document imports GET, GET `/{id}/document`, POST `/reread`, `/{id}/dismiss`; contracts GET/POST, PUT/DELETE `/contracts/{id}`; housing costs.

## 7. Tests

`tests/FullWorth.Backend.Tests/Compensation/` (16 files, about 3,800 lines). Tax reference values in `CompensationCalculatorTests.cs`: BMF PAP 2026 (:22-37), class V limits 2026 (:485), §32a amounts at 60,000 € from 2018 (:497-504), basic allowance per year (:510-519), pinned snapshots per year (:567-573). `CompensationCoreIsolationTests.cs` keeps the engine free of dependencies. All worth taking.

## 8. Links

No package only for this part. Reads only the space membership, Paperless, its AI bridge and the purchase price index; writes only its own tables and files. No link to bookings, currency, notices or audit (Gehalt adds audit through the base).
