# State

Short hand-over page. History goes to `docs/history/`.

**Active again (2026-12-13, owner: full speed, correct before fast, no stopgaps).** 1.0 = milestones 1, 2, 3 and 6; 4 and 5 in 1.1 ([SCOPE.md](SCOPE.md)). Milestones 1 to 3 may run in parallel.

## Done
- Scope, inventory, architecture, decisions; slice 1a (engine) on `dev`.
- Slice 3b step 1 (pension projection and compare, pure engine, tests) on `m3b-projection`; step 2 (services) waits for 3a.
- Plans: [plans/M1.md](plans/M1.md), [plans/M2.md](plans/M2.md), [plans/M3.md](plans/M3.md).

## On branches, not merged
- `tax-2027`: tax year 2027 (SV values 2027 final; tariff, allowances, childless care surcharge still 2026 law, DECISIONS 15). Merge after the combined check.
- `m1b-data`: slice 1b (services, isolation tests). **Holds the stopgap `AppAudit`** (and `m2a` inherits it): not merged until the base has an app audit.
- `m2a-documents`: slice 2a (parsers, documents, payslips, contracts). Waits for 1b.
- `m2b-paperless`: Paperless reader and connection. **Only a template for the base** (owner, 13 Dec: no stopgaps); never merged.
- Combined check of `tax-2027` + `m1b-data` + `m2a-documents` in worktree `../gehalt-integ` (branch `integ-m1`, not pushed).
- Page drafts: Juloc/ui-designer branch `gehalt-m1-drafts` (worktree `../ui-designer-gehalt`), being fixed after the chief's review (dark mode, phone tables). Then shown to the owner.

## Waits for the base (asked the base chief 13 Dec)
App audit; RowSecret; `Files.SaveAsync`; a public address guard; Paperless reader module; background jobs for apps; text recognition (`ITextReader`, owner: wait, no PDF package). Slices 2b, 2c and 3c wait for these; the plans of M2/M3 must drop their stopgap steps.

## Stopped 13 Dec 17:15 (coordinator: every non-focus chat waits until midnight)
All agents stopped, no devq job queued. All work is pushed; nothing is merged into `dev` since the plans and reviews.
- Bundle waiting for its full check: local branch `merge-2027` in `../gehalt-2027` = dev + `tax-2027` + `base-2.0.0` (base v2.0.0 synced) + `m3b-projection`. The earlier full check of dev + 2027 was green except the walkthrough (404 on `/files/…f2/thumb` of the start app's example pages, base 2.0.0-dev.68); recheck on 2.0.0, then merge the bundle into `dev` (merge, `dev` moved on since).
- Fix branches from the review wave ([reviews/2026-12-13-FIXES.md](reviews/2026-12-13-FIXES.md)), built but **not yet checked or gated**: `m3b-fix` (pension 8 findings), `engine-history-fix` (from `merge-2027`), `engine-tax-fix` (from `merge-2027`), `m2a-documents` (parsers + documents 3, 8). Read each diff against its review file, then one quick check per branch.
- Still to brief: salary services fixes 1, 2, 3 (service half), 4, 5, 6 (service half) on `m1b-data`, after `engine-history-fix` is merged; price index values (engine-history 8) looked up live.
- Page drafts: Juloc/ui-designer `gehalt-m1-drafts` fixed (dark, phone tables, one add button, 2027 hint, lines chart, field width); the pictures were never shot (queue). Shoot script `/tmp/claude-1000/gehalt-shoot.sh` (scratch, may be gone): renders each draft at 375/1440, light/dark (`data-scheme="dark"` on html). Look, then send pictures to the coordinator.

- Superseded scratch: `wip-integ-m1` (old combined check of 2027 + 1b + 2a; not needed, delete when clean).
- Only on the old PC, not on GitHub: the draft shoot script and old screenshots in a scratch folder, local check caches. No keys, accounts or test data were set up here.

## Next
- Re-plan M2 2b/2c and M3 without stopgaps once the base chief answers; meanwhile M3a/M3b (pension data, projection) if they need none of these parts.
- After 18 Dec: the 2027 tariff and PNOG, once promulgated.

## Open
- Finanzen chief: the pension-value capability (1.1).
- Owner: page drafts and the final colour (from pictures); benchmarks' source (1.1).
