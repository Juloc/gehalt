# State

Short hand-over page. History goes to `docs/history/`.

**Stopped 2026-12-14 00:00 (owner: work without his new word is capped; the coordinator wakes chats for agreed work).** 1.0 = milestones 1, 2, 3 and 6; 4 and 5 in 1.1 ([SCOPE.md](SCOPE.md)).

## On `dev` (all checked green on GitHub before the merge)
- Engine (slice 1a) with the fixes of the history, price index and bike leasing review (`engine-history-fix`).
- Tax year 2027 (SV values 2027 final; tariff, allowances and childless surcharge still 2026 law, DECISIONS 15).
- Base 2.0.1-dev.7; the build workflow runs base's quick check on every branch, so `base/tools/check-gh.sh` works (the repo is public).
- Pension projection (slice 3b step 1).

## Next step, in this order
1. **`engine-tax-fix-2`** (worktree `../gehalt-etfix`): the tax-core review fixes plus two defects the chief found (class V threshold W1 must stay 14,071 for 2026: derive it from the unrounded tariff; the pinned historical snapshot values move by the full-euro floor and need new values with the reason). Then check-gh, merge. Its decisions renumber to 24-29.
2. **`m3b-fix-2`** (worktree `../gehalt-m3bfix`): the pension projection review fixes plus the month-end rule (`MonthState` must use `MonthsBetween`; test today 2027-01-31, until 2027-02-28 → 0 paid) and the renamed known-limit test. Its decisions are 19-23. Then check-gh, merge.
3. **Slice 1b** (`m1b-data`, worktree `../gehalt-m1b`): merge dev; **no stopgap**: drop `AppAudit` and migration 004, write audit lines through base's `AuditStore.AddAsync(c.Tx, c.Caller.Name, event, c.Client.Address, detail, c.Ct)`; finish the plan's services and tests; the salary-services review fixes 1-6 (service halves; adapt to `HistoryPatchUpdate` and `HistoryChain`). One builder, about 2 hours.
4. `m2a-documents`: rebase its audit on base's `AuditStore` the same way once 1b is in.
5. Page drafts of milestone 1 are merged in Juloc/ui-designer `dev` (14 pages). Pictures for the owner still to make (needs a browser through devq), then his choice.
6. Re-plan M2 2b/2c and M3 without stopgaps (base parts: Files.SaveAsync, Paperless module, jobs, OCR); RowSecret is in base now.

## Open
- Finanzen chief: the pension-value capability (1.1).
- Owner: choice of the page drafts and the final colour; benchmarks' source (1.1); whether the superseded branch `wip-integ-m1` is deleted.
- Review follow-up: engine-history F15 (two bike-leasing tests still use ranges), F8 (price index values before 2018 and after July 2026, from Destatis).
