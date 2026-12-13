# Architecture

How Gehalt is built. [SCOPE.md](SCOPE.md) says what, this page says how. FullWorth is a reference for rules and quirks ([inventory/salary.md](inventory/salary.md), [inventory/pension.md](inventory/pension.md)), not a source of data.

## 0. In one page

- **An app on the base** (CODE-01 to CODE-07): ASP.NET Core, server-rendered pages, plain SQL (DATA-01, DATA-02), sign-in through JulOS or its own account, texts in German and English.
- **The engine stays pure.** FullWorth's gross-to-net engine is ported as the folder `src/Gehalt/Logic/Engine` (namespace `Gehalt.Engine`) with no I/O, together with its tests. Base allows no library project under `src/` (SVC-01), so a test (`EngineIsolationTests`) keeps the folder pure: System namespaces only, and no file outside it in that namespace. Only names change; the rules are not rewritten from memory.
- **One owner per row.** Every table has `user_id` referencing `users` with `on delete cascade` (DATA-03). FullWorth's spaces are not taken. Sharing comes in milestone 5 through the base's share rules (section 8), never through an exception here.
- **Euro only in 1.0.** The engine is German payroll, and German occupational pensions are paid in euro. Amounts are `numeric(14,2)` euro; no currency column and no rate table (decision in DECISIONS.md). A statement in another currency is refused by the review, not converted.
- **Two kinds of monthly figures, always marked.** Gross and net of a month come from a confirmed payslip (`payslip`) or, without one, from the profile in force that month (`computed`). Every figure says which. Nothing computed is ever stored as if it were read.
- **One way in for documents.** Upload and Paperless both make a *document* (the original in the base's file part) and a *reading* (draft). The person reviews the draft and commits it; only the commit writes payslips, contracts or pension data (section 4).
- **Read without AI first.** Text from the file, then the ported deterministic parsers. Only when a required field is missing or unsure, the AI is asked through the base's `HubAi` (AI-01), with the text and a strict schema; it fills only empty fields and its confidence is capped. Without JulOS the app reads anyway.
- **Background work in the app**: one runner of its own, like Finanzen's (Finanzen ARCHITECTURE 6.3), for reading documents and the Paperless search. It moves to the base when the base offers one.
- **Every change is audited** with the base's audit (event names in section 9). No amount appears in a log.

## 1. Projects

| Project | What |
|---|---|
| `src/Gehalt/Logic/Engine` | (inside the app) the ported engine: tax years, calculator, company car, bike leasing, price index, salary history (merge of patches, profile per date), contract change log and reconciliation, payslip and contract text parsers, pension statement parser, pension projection. Pure functions, `TimeProvider` passed in where time matters (CODE-05) |
| `src/Gehalt` | the app made by `new-app.sh`: pages, services, SQL, runner, documents, capabilities |
| `tests/Gehalt.Engine.Tests` | the ported reference tests (tax, parsers, history, projection): pure logic (TEST-01) |
| `tests/Gehalt.Tests` | the base's app tests plus isolation (two people, every route), migrations, the capability doors |

## 2. The data in plain SQL

Numbered scripts (DATA-02). Each milestone adds its own. Column lists are the starting point; the builder's plan of each milestone names them exactly.

### 2.1 Milestone 1: profile and history

- `profiles (user_id pk, payload jsonb, pay_day smallint null, updated_at)`: the engine's input as JSON (it is the engine's own shape, read and written whole). `pay_day` is the usual day of the salary payment, for the expected salary.
- `history_events (id, user_id, effective_date date, sort_order int, event_type text check (...), title, note, patch jsonb, created_at)`: a dated change as a merge patch on the profile. Event types as FullWorth: salary, tax, marriage, child, family, worktime, benefit, company-car, pension, insurance, job, other, combined.
- `other_income (id, user_id, income_type, label, monthly_amount numeric(14,2), valid_from, valid_to null, counts_toward_personal_income bool, note)`: kept because it is small and was part of the salary pages; it never enters the salary calculation.
- **The profile in force on a date** = the base profile with every event up to that date applied in order (`effective_date`, `sort_order`). One function in the engine, with FullWorth's tests.

### 2.2 Milestone 2: documents, payslips, contracts

- `documents (id, user_id, file_id → base file, sha256, kind check (payslip, contract, pension_statement, other), source check (upload, paperless), paperless_id null, status check (pending, reading, needs_review, committed, dismissed, failed), attempts, error_code null, draft jsonb null, reader text (parser, ai, manual), confidence, created_at, committed_at)`; unique `(user_id, sha256)`, unique `(user_id, paperless_id)`. A dismissed row stays, so the same document is not found again.
- `payslips (id, user_id, period date (first of month), gross, net, payout, wage_tax, solidarity, church_tax, pension_ins, unemployment_ins, health_ins, care_ins, company_car_benefit, bav_employee, bav_employer, bonus, note, document_id null, created_at)`; **unique `(user_id, period)`**: FullWorth let a second payslip for the same month in (inv. salary 1). A correction slip replaces the month after asking.
- `contract_states (id, user_id, valid_from, kind check (contract, addendum), gross_monthly, employer, weekly_hours, vacation_days, company_car, bav_employer_share, notice_period, position, extras jsonb, note, document_id null)`. The change log and the check against payslips are computed (engine), not stored.
- `paperless_connections (user_id pk, base_url, token_sealed bytea, query, last_seen_id, last_run_at, last_error)`: the token sealed with the base's `SecretBox`, bound to its row (as Finanzen 1.3). Never in an answer, a log or the audit.

### 2.3 Milestone 3: occupational pension

As FullWorth's six tables (inv. pension 1), per person instead of per space, euro only, with these changes:
- `pension_contracts`: policy number **sealed** (`SecretBox`) plus its last four digits. No blind index: a person has few contracts, so matching opens them in memory. Route and status as FullWorth's checks.
- `pension_snapshots`: unique `(contract_id, effective_date, document_sha256)` nulls not distinct; `is_current` = the newest date, chosen by one rule when read, not kept up to date by hand.
- `pension_contributions` (append only), `pension_allocations` (**with** `document_id`, set on commit; a document with allocations cannot be deleted: FullWorth's defect, inv. pension 7), `pension_costs`.
- Statements are `documents` of kind `pension_statement` (2.2); there is no own document table.

### 2.4 Milestone 4: benchmarks

Static data in the engine, only after the licence is cleared (SCOPE). No table.

## 3. The engine

- **Tax years** stay in code (`TaxYearTable`), each with its legal source. **A year outside the table is never clamped silently**: the result carries "rules of year X used for year Y", and the page shows it. Before 1 January of a year its parameters are added from the official sources (BMF PAP), looked up live (C-17), with a reference test from the BMF calculator.
- **Real change**: the consumer price index (Destatis, VPI 2020=100) in code with its source and data date, updated by hand. Its licence is confirmed before milestone 1 is closed.
- **Monthly figures** (`MonthFigures(month) → gross, net, source, profile date)`): a confirmed payslip wins; else the profile in force, computed by the calculator, divided into the months as the profile's payments (12/13/14, bonus month) say. FullWorth's guess of the 13th salary from June/November is not taken: the profile says the month.
- **Expected salary** (`NextSalary(today) → date, net, source`): the next `pay_day` (moved to the working day before a weekend), the net of the last payslip if the profile has not changed since, else the computed net. Unknown when the profile is empty.

## 4. Documents and reading (milestone 2, statements in milestone 3)

1. **In.** Upload (PDF, JPEG, PNG, WEBP; the base's file part decides the type by its first bytes, FILE-02) or a Paperless find (section 5). Same SHA-256 for the same person: refused with a link to the existing document.
2. **Text.** Paperless's own text when the document came from there and is usable; else the base's optional text-recognition module (owner, 2026-12-11: OCR as a base module). Its engine is the one the owner chose in Belege: PdfPig for the text layer of PDFs (and the embedded page image of scanned pages), RapidOcrNet (PaddleOCR through ONNX, pure .NET) for images. Belege builds it and hands it to the base; Gehalt only uses the base's part (`ITextReader.ReadAsync(bytes, kind)` → lines with boxes and word confidence, the name may change). Gehalt builds no OCR of its own and adds no OS packages.
3. **Parse.** The ported parsers (payslip, contract, pension statement) give a draft with a confidence and provenance per field (page, label; no values in logs).
4. **AI, only when needed.** Required fields missing or confidence under the threshold, and the person has the AI turned on: `HubAi.AskAsync` with the text (cut at 24,000 characters), a strict JSON schema, "invent nothing". It fills only empty fields; its confidence is at most 0.55; the draft says which fields came from the AI. Images are never sent.
5. **Review.** The person sees the original next to the draft, corrects, and commits. The commit writes in one transaction and is audited. A payslip for a month that has one, or a snapshot for a date the contract has, asks before replacing.

The runner reads `pending` documents in the background (section 7); the page shows the real step ("reading text", "asking the AI", "ready to check") and offers "read again" on error.

## 5. Paperless (milestone 2)

- One connection per person: address, API token (sealed), a query (default: document types matching `(lohn|gehalt|entgelt|verdienst)s?abrechnung` and `arbeitsvertrag|anstellungsvertrag|vertragsnachtrag|vertragsänderung`, editable).
- Read only: `GET api/documents/?query…` (paged, newer than the last seen id), `GET /{id}/`, `GET /{id}/download/`. Never `post_document`. At most two requests at a time, retries with backoff.
- Each find becomes a `documents` row with **its own copy** of the original in the file part, so Gehalt works without Paperless. Dismissed finds stay as rows and are not found again.
- **A part for the base** (C-14), **built by Gehalt** (agreed with the Belege chief, 2026-12-11) as a marked stopgap in milestone 2 and handed to the base; Belege takes it then. Belege's needs are part of it: per-person connection, token sealed, query with `ordering=id` and `id__gt` from a baseline that moves only when nothing failed, at most 2 requests at once, retry on 429/5xx with `Retry-After`, else 2/4/8 s, original at most 25 MiB checked by its first bytes, the document's `content` text, the address checked like the base's connections (resolved-address rule). **Shape agreed with the base chief (2026-12-11):** in `Integrations/Paperless/`, every file with a comment "stopgap, hand over to base (C-14)"; no Gehalt types in its API (it returns documents, text and bytes, never payslips); settings through `SettingRule`; the chief tells the base chief when it is ready, and the base takes it over. **Also for paper** (agreed 2026-12-12, P6 and P7 in the shared reading-module note): documents with an optional query, no type filter required; `created` and `modified`; the name lists of correspondents, document types, tags and custom fields, and custom-field values per document; the original (`/download/?original=true`) and the archive version (`/download/`) as two calls; one source interface (list with a cursor offering both `id__gt` and `modified__gt`; get: original, text, created, kind, sender, tags), so `paper.documents` v1 can replace it unchanged. When the app `paper` exists, its capability replaces Paperless (SCOPE).

**The doors of the connection (slice 2b, no page yet):** `GET /api/paperless` (address, query, last run, last error code, `hasToken`; never the token), `PUT /api/paperless` (address, token or none, query; the address is checked and the connection tested before anything is stored; no token keeps the stored one, but only for the same address), `DELETE /api/paperless`, `POST /api/paperless/test`, `GET /api/paperless/preview` (the first 20 finds, nothing stored), `GET /api/paperless/names?kind`. Read needs `documents.read`, the others `documents.write`. The token is sealed by the base's `SecretBox`, bound to the row (`RowSecret`), and is in no answer, log or audit row. The reader refuses loopback and link-local targets and allows plain http only to a private network, judged on the resolved address.

## 6. Pension (milestone 3)

- Contracts, snapshots, contributions, allocations, costs as FullWorth (inv. pension 1), per person, euro.
- **Statements** through section 4 with the ported `PensionStatementParser`; matching on commit by policy number, then provider + tariff + employer, then provider + retirement date; a clash asks.
- **Projection**: the ported calculator (inv. pension 4), read only, blockers listed, never dropped. Compare of two variants with its cause.
- **What FullWorth wrote into finance** (an asset, a value history, a fixed cost) **is not written by Gehalt.** Gehalt offers it (section 8) and Finanzen reads it.

## 7. The background runner

One `BackgroundService` as in Finanzen 6.3: starts a minute after `ApplicationStarted`, a tick every 5 minutes or at `Wake()` (an upload wakes it), one advisory lock per tick, each job in its own `try`.

| Job | Due | What |
|---|---|---|
| `read_documents` | every tick | the oldest `pending` documents, one after another, at most 3 per tick; a document fails after 3 attempts with its error code |
| `paperless_search` | hourly per connection | new finds since `last_seen_id`; the last error is shown on the connection |

## 8. Capabilities and sharing (milestone 5)

**Gehalt offers** (CONTRACT-03: `ConnectOptions` scopes, an `ApiDoor` each, `ConnectedApps.PassAsync`):

| Scope | Door | Answer |
|---|---|---|
| `salary.read` | `GET /api/cap/salary/expected` | next payment: date, net, source |
| `salary.read` | `GET /api/cap/salary/months?from=&to=` | per month: gross, net, source (`payslip` or `computed`) |
| `pension.read` | `GET /api/cap/pension/contracts` | per contract: id, name, current value and its date, and all snapshot dates and balances (so Finanzen's history is complete, unlike FullWorth's trigger) |

The field names are fixed as files in `base/docs/capabilities/` with Finanzen. A call reads only the data of the person the key was made for, never a share (as Finanzen 19.2). Whether the employee share of the pension is also offered as a fixed cost is open with Finanzen (SCOPE).

**Gehalt uses** Finanzen through `AppConnections`, each only when connected, each with a page that works without it: booking search (the salary payment of a month next to its payslip), fixed costs ("what is left"), spending per category (prices), balances (pension forecast).

**Sharing**: a read-only release of all one's Gehalt data to one person, through the base's share rules (DATA-03 and SEC-03 as changed for Finanzen). The household view adds both people's monthly net; a person without a release is not in it. Gehalt takes the base's share part; it builds none of its own.

## 9. Audit, tests, checks

- Audit events: `profile.updated`, `history.added/updated/deleted`, `other_income.*`, `document.uploaded/read/committed/dismissed/deleted`, `payslip.*`, `contract_state.*`, `paperless.connected/removed`, `pension.contract.*`, `pension.snapshot/contribution/cost/allocation.added`, `share.*`. Ids and kinds only, no amounts.
- Tests: the ported engine tests; isolation (person B never reads or changes A's rows, on every route and door); migrations; the payslip month rule; the sealed token never in an answer.
- Checks run through `base/tools/check.sh` under `devq nice -n 10` (C-08, C-25); every page is looked at on the phone (375 px) and wide, light and dark (C-10).

## 10. Not decided here

- Page layout and routes: designed per milestone (whether with three drafts per page as in Finanzen is asked of the owner).
- The accent colour of the app (COLOR-01).
