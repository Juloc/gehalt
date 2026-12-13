# State

Short hand-over page. History goes to `docs/history/`.

**PAUSED (2026-12-12, the owner's decision: Finance and the like wait while JulOS, the main apps, To-Do and Calendar come first).** Go on only when the owner or the JulOS chief says so.

## Done
- Scope agreed ([SCOPE.md](SCOPE.md)); inventory ([INVENTORY.md](INVENTORY.md), [inventory/](inventory/)); architecture ([ARCHITECTURE.md](ARCHITECTURE.md)); decisions ([DECISIONS.md](DECISIONS.md)).
- App made from base 2.0.0-dev.68; private repo, branches `main` and `dev`.
- Slice 1a merged: the engine in `src/Gehalt/Logic/Engine`, FullWorth's reference tests, 119 tests green, check green.

## Where it stopped
- **Slice 1b** (data and services, plan exact in [plans/M1.md](plans/M1.md)): branch `m1b-data`, worktree `../gehalt-m1b`, pushed. Only step 1 is done (migrations 003 and 004, `AppAudit`); steps 2 to 8 are open. Not checked yet. To go on: a Sonnet builder with the same brief, starting at step 2.
- **Page drafts of milestone 1** ([plans/M1-drafts.md](plans/M1-drafts.md)): not started. The UI-Designer chief agreed: a builder adds them to Juloc/ui-designer on branch `gehalt-m1-drafts` from its `origin/dev` in its own worktree (only `designer/src/live/gehalt/` or `mock/gehalt/` and `designer/src/apps/gehalt.json`, never `designer/site`), then tells the UI-Designer chief.
- **Slice 1d** (tax year 2027): the research of the official 2027 values was stopped before it reported; start it again. Must be in before 1 January 2027, or the app uses the 2026 rules for 2027 and says so (DECISIONS 4).

## Open with others
- Finanzen chief: the pension-value capability and the employee share as a fixed cost (before milestone 5).
- Base chief: OCR as an optional base module (built by Belege, PdfPig + RapidOcrNet); the Paperless reader (built by Gehalt in milestone 2, shape in ARCHITECTURE 5, incl. paper's needs P6/P7); an app audit table like Finanzen's (C-14); sharing (DATA-03, SEC-03).
- Owner: the final colour (green is temporary); the benchmarks' licence before milestone 4.
