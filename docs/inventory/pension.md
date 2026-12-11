# Inventory: FullWorth's occupational pension (bAV), read only (2026-12-11)

Found by a search agent and checked against FullWorth's `docs/PENSION.md`. Paths are in the FullWorth repository. Its `docs/PENSION.md` names `features/pension-projection.js`, which does not exist; the front end is `src/FullWorth.Web/wwwroot/pages/pension/projection.js`. Pension does not read payslip or compensation data; payslip bAV fields exist only in `Modules/Compensation/PayslipExtraction.cs:119-150`.

## 1. Data model (`Modules/Pension/PensionModels.cs`, `PensionModelConfiguration.cs`)

Every row belongs to a space (`FullWorthSpaceId`), not to a user; writes need the space's owner role. Money is `numeric(20,8)`, currency `char(3)` upper case, default EUR. Snapshots use the contract's currency, and the contract's currency is locked once snapshots exist (`PensionStore.cs:406,514`). About 45 `CK_Bav*` CHECK constraints hold the allowed values below.

| Table | One row is | Key fields |
|---|---|---|
| BavContracts | a contract | provider name and normalised `ProviderKey`, tariff; policy number encrypted (AES-GCM), an HMAC blind index and the last 4; route (direct_insurance, pension_fund, pension_scheme, provident_fund, direct_commitment, other); status (active, paid_up, in_payout, transferred, terminated); employer, holder, insured; start, retirement and end date; guarantee quota %; annuity factor per 10,000. `AssetId`, `RecurringContractId` point into finance. Unique (space, provider, lookup) |
| BavSnapshots | a dated state | `EffectiveDate`; balance, guaranteed balance, surrender value, security/fund split; guaranteed and projected capital and annuity. A projection only with `ProjectionBasis` (document_guaranteed, document_forecast, simulation) and its return %. Source, `DocumentSha256`, confidence, `IsCurrent`. Unique (contract, date, sha) NULLS NOT DISTINCT; one current per contract |
| BavContributions | a dated contribution arrangement (append only) | `ValidFrom`, `ValidUntil`, `EndReason`; cycle (monthly, quarterly, semiannual, yearly, one_off); employee share, employer subsidy, employer share, stated total. Tax and social-insurance saving and net effort only with `TaxEffectSource` (document, payslip, simulation), by CHECK |
| BavInvestmentAllocations | a fund position at a date | fund name, ISIN, weight %, amount, ongoing charges % and "estimated", asset class, snapshot and document id |
| BavCosts | a cost item | kind (acquisition, administration_*, fund, guarantee, risk_premium, payout, effective_cost, other); basis (fixed_amount, percent_of_contribution/capital/sum/annuity); amount or percent; timing (incurred, ongoing, future); `IsEstimated` and `EstimateBasis`; `ContinuesWhenPaidUp` |
| BavDocuments | an uploaded file | `Sha256` unique per space, kind, name, media type, size, pages, storage path, encryption; extraction status (pending, parsed, reviewed, committed, failed), confidence, source (deterministic, codex, manual), draft JSON, error category, text layer used, reviewer |

## 2. What it writes into finance (`Modules/Pension/PensionStore.cs`): the future capability

- **Asset per contract.** Creating a contract inserts an asset (kind `insurance_pension`, name "Provider · Tariff", value 0, `IncludeInNetWorth` from the request) (:354-366). Updating syncs name and the net-worth flag (:432-441). Deleting removes the asset if its kind is still `insurance_pension` (:448-493).
- **Value.** A snapshot becomes current only if its date is ≥ the newest one; then the asset gets balance, currency and date (:570-601). Guaranteed and projected figures never reach the asset. An older statement entered later does not move the value back.
- **Value history** is written by a database trigger on the asset (`TR_Assets_MirrorValuation`), not by pension. So a new contract makes a 0-value history row, and back-dated snapshots never appear in the history.
- **Fixed cost for the employee share** (`SyncEmployeeShareContractAsync` :731-830), on every added contribution: the arrangement in force today (newest non-one-off with `ValidFrom` ≤ today) gives one recurring contract per bAV contract (kind `insurance`, "Provider · bAV Eigenanteil", amount = employee share only, cycle monthly/quarterly/every 6 months/yearly). Ended or ≤ 0: the recurring contract is stopped, never deleted. Deleting the bAV contract stops it with a "detached" note.
- **Currency** through finance's rate table to the space's base currency, each value at its own date's rate; a missing rate makes the result incomplete, never 1:1.

For Gehalt this becomes an offer to Finanzen (SCOPE, Capabilities): per contract its current value, currency and date, and the dated snapshots (all of them, so the history can be right, unlike FullWorth's trigger). Whether the employee share is offered as a fixed cost is open with Finanzen.

## 3. Statements

- Upload .pdf, .jpg, .jpeg, .png, at most 12 MB; extraction up to 8 MB (`PensionDocumentStore.cs:41-51`).
- Text (`PensionDocumentTextSource.cs`) through command-line tools, not packages: `pdftotext -layout` (up to 30 pages); if a page has fewer than 40 characters on average, `pdftoppm -r 220` and `tesseract -l deu+eng --psm 6`. Installed as apt packages `poppler-utils`, `tesseract-ocr`, `tesseract-ocr-deu` (Dockerfile, no versions pinned).
- AI optional (`PensionDocumentCodexStructurer.cs`, FullWorth's own bridge): fills only what the parser left empty, confidence at most 0.55, no tax fields. In Gehalt: HubAi through JulOS (AI-01).
- Parser (`PensionStatementParser.cs`): generic German labels, no provider-specific formats; confidence 0.90 same line, 0.75 joined line, 0.60 derived, 0.80 keyword. Route from keywords. Draft records in `PensionDocumentContracts.cs:71-145`; a projected value only with its stated return; provenance per field (page and label) and a list of unresolved fields.
- Flow: upload, store, extract, draft, review (`PUT review`), commit (one transaction, creates or matches the contract; policy number clash 409). Same SHA-256 again: 409. On commit, a snapshot date the contract already has is skipped. Matching: policy number, then provider + tariff + employer, then provider + retirement date.
- Storage: AES-256-GCM per file under a volume, `yyyy/MM/{id}.bin`. In Gehalt: base's file part (FILE-01 to FILE-05).

## 4. Projection (`PensionProjectionCalculator.cs`, `PensionProjectionStore.cs`, writes nothing)

- Inputs: contracts (default all), return % (3/5/7/custom, default 5), retirement date (optional), continue contributions.
- Per contract: balance from the current snapshot; whole months until retirement; monthly contribution = (employee + employer + subsidy) × payments per year / 12 in the contract's currency.
- Monthly factor (1 + (r − cost%)/100)^(1/12); each month capital = (capital + contribution) × factor; after `ValidUntil` growth without contributions. Cost % = newest `effective_cost`, else the newest row per kind (percent of capital only, not incurred, not expired; for paid_up only the continuing ones). Annuity = capital / 10,000 × annuity factor.
- Blockers listed, never dropped: no_retirement_date, no_balance, already_due, missing_rate.
- Output: row per contract, totals in base currency, `IsComplete`, missing currencies. Compare: delta of capital and annuity with a cause (costs, guarantee, investment_concept, none, different_assumptions).

## 5. Routes (`/api/pension`)

GET `/overview`; contracts GET/POST `/contracts`, POST `/contracts/match`, GET/PUT/DELETE `/contracts/{id}`; GET/POST `/contracts/{id}/snapshots`; POST `/contracts/{id}/contributions`, `/costs`, `/allocations`; documents POST/GET `/documents`, GET/DELETE `/documents/{id}`, GET `/documents/{id}/content`, PUT `/documents/{id}/review`, POST `/documents/{id}/commit`; POST `/projection`, `/projection/compare`. Pages `/pension`, `/pension/vertraege`, `/pension/verlauf`, `/pension/dokumente`, `/pension/simulation`.

## 6. Tests

`tests/FullWorth.Backend.Tests/Pension/`: 7 files, about 97 tests (parser, documents, storage, contracts, employee share, honesty rules, projection). Statement texts are inline strings written for the tests (no files, made-up numbers): worth taking. Plus 4 wealth tests and 26 UI baseline tests (not taken).

## 7. Other

- No NuGet package only for pension; poppler and tesseract are OS tools.
- Audit events for every change (`pension.contract.created` … `employee_share.stopped`).
- **Defect not to repeat:** `BavInvestmentAllocations.BavDocumentId` is never set (`PensionStore.cs:917ff`), and deleting a document does not check allocations.
