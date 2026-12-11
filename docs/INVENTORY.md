# Stock-taking: salary and pension in FullWorth (2026-11-30, read only)

**Completed 2026-12-11:** the details are in [inventory/salary.md](inventory/salary.md) and [inventory/pension.md](inventory/pension.md). What Gehalt takes is decided in [SCOPE.md](SCOPE.md); housing costs, scenarios, optimizer, negotiation and the browser (Wasm) build of the engine are not taken.

Salary is FullWorth's **Compensation** module (`/compensation`), pension its **Pension** module (`/pension`, occupational pension). Line counts rounded.

| Part | Where in FullWorth | Size | What it does | Notes |
|---|---|---|---|---|
| Gross-to-net engine (German rules) | `src/FullWorth.Compensation.Core/` | 1,670 | tax year parameters, tax classes I–VI with factor, social insurance, church tax, 12/13/14 payments, bonus, part year, company car, occupational pension, employer cost, bike leasing | pure library, no DB or I/O: **take as is**; not exact for private health insurance, Midijob, some special payments |
| Profile, scenarios, compare, negotiation, optimizer | `Modules/Compensation/CompensationStore.cs`, `…Endpoints.cs`, `…Insights.cs`; pages `compensation/*.js` | 520 + 1,800 | saved profile and named scenarios; optimizer (+3/5/10 %, part time, employer budget) | plain SQL already, JSONB rows |
| Salary history ("Verlauf") | `CompensationHistory*.cs`, `history.js` | 935 + 370 | dated events store only what changed; profile in force per date, real vs nominal change, year by year | worth taking |
| **Salary levels per year** | `contracts.js` (`salaryLevels()`) | 50 | each change of contracted gross starts a level; raise in €/month, €/year, % | front end only |
| **Annual gross in parts** | `verlauf.js` (`compositionHtml`), `shared.js` (`splitSpecialPay`) | 30 | base, 13th salary, bonus, company car per year | the 13th-salary detection is a guess (June/November, ~half a month) |
| Payslips | `Payslip*.cs`, `payslip-overview.js` | 750 + 360 | upload PDF/image, OCR, optional AI, regex fallback, review, monthly record, net change explained | document upload; AI goes through the JulOS gateway in the rebuild |
| Contracts and payslip check | `EmploymentContract*.cs`, `Contract*.cs`, `contracts.js` | 620 + 390 | contract states, change log, payslip gross compared with the contract | worth taking |
| Paperless finds | `DocumentImport*.cs`, `paperless-finds.js` | 550 + 280 | finds payslips and contracts in Paperless, review before saving | external service; shared with receipts |
| Pay against prices | `InflationSeries.cs`, `purchasing-power.js` | 30 + 360 | pay against consumer price series; optional receipts price index | static data |
| Salary benchmarks | `SalaryBenchmark*.cs`, `salary-benchmarks-de.json` | 710 + 1,520 JSON | median/P25/P75 by job, state, experience | static data, check its licence before publishing |
| Other regular income | `CompensationOtherIncome*.cs`, `other-income.js` | 550 + 140 | pensions or benefits received, valid from/to | |
| Housing costs | `HousingCost*.cs` | 190 | heating, water, electricity per period | not salary: finance or home instead? |
| Occupational pension contracts | `Modules/Pension/*` (EF Core) | 2,700 + 1,660 | contracts, snapshots, contributions, funds, costs | **writes into finance**: an asset per contract (net worth), its value history, a fixed cost for the employee share; needs a rewrite to plain SQL |
| Pension statements | `PensionDocument*.cs`, `PensionStatementParser.cs`, `documents.js` | 3,490 + 1,120 | upload, extract, review, snapshot; duplicates refused | parser (~1,240 lines) reusable |
| Pension projection | `PensionProjection*.cs`, `projection.js` | 880 + 660 | variants of the future balance; never written back as a value | self-contained |
| Tests | `tests/…/Compensation/`, `…/Pension/` | 7,200 | tax reference values, ceilings, parsing, history, pension | the reference values are worth keeping |

**Tied to finance:** pension creates assets, value history and a fixed cost in finance and uses its currency table. In the rebuild that becomes a capability between the two apps (the owner decided 2026-11-30: a pair key opens all data of the linked apps). Nothing here reads bank bookings; finance offers "find the salary payment" and "expected salary" to Gehalt (finance's SCOPE).
