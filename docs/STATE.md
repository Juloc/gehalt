# State

Short hand-over page. History goes to `docs/history/`.

**Stopped 2026-12-14 00:00 (owner: work without his new word is capped; the coordinator wakes chats for agreed work).** 1.0 = milestones 1, 2, 3 and 6; 4 and 5 in 1.1 ([SCOPE.md](SCOPE.md)).

## On `dev` (all checked green on GitHub before the merge)
- Engine (slice 1a) with the fixes of the history, price index and bike leasing review (`engine-history-fix`).
- Tax year 2027 (SV values 2027 final; tariff, allowances and childless surcharge still 2026 law, DECISIONS 15).
- Base 2.0.1-dev.7; the build workflow runs base's quick check on every branch, so `base/tools/check-gh.sh` works (the repo is public).
- Pension projection (slice 3b step 1) with the fixes of its review and the whole-month rule at month ends (`m3b-fix`).
- Tax-core review fixes (`engine-tax-fix-2`, DECISIONS 24-29): full-euro income tax, class V W1 from the unfloored tariff (14,071 for 2026), class III Pauschbetrag, child units per class, bAV limits, Mindestvorsorgepauschale; pinned historical values moved by the floor.

## Next step, in this order
1. **Slice 1b** (`m1b-data`, pushed; make a new worktree from `origin/m1b-data`): merge dev; **no stopgap**: drop `AppAudit` and migration 004, write audit lines through base's `AuditStore.AddAsync(c.Tx, c.Caller.Name, event, c.Client.Address, detail, c.Ct)`; finish the plan's services and tests; the salary-services review fixes 1-6 (service halves; adapt to `HistoryPatchUpdate` and `HistoryChain`). One builder, about 2 hours.
2. `m2a-documents`: switch its audit to base's `AuditStore` the same way once 1b is in.
3. Page drafts of milestone 1 are merged in Juloc/ui-designer `dev` (14 pages). Pictures for the owner still to make (needs a browser through devq), then his choice.
4. Re-plan M2 2b/2c and M3 without stopgaps (base parts: Files.SaveAsync, Paperless module, jobs, OCR); RowSecret is in base now.

## Open
- Finanzen chief: the pension-value capability (1.1).
- Owner: choice of the page drafts and the final colour; benchmarks' source (1.1); whether the branch `wip-integ-m1` is deleted. Not yet: 14 of its commits are not in dev (13 are on `m2a-documents`, the 14th is its own 2027 commit; dev has 2027 from another one). Once `m2a-documents` is in dev, run `git cherry origin/dev origin/wip-integ-m1` again and tell the coordinator, who asks the owner again.
- Tax-core follow-up: the engine keeps the cents of the Vorsorgepauschale (taxable income 73,319.03 in the Soli 2025 test, which now compares the full euro); check whether the PAP rounds it up to the full euro and fix the engine if so.
- Review follow-up: engine-history F15 (two bike-leasing tests still use ranges), F8 (price index values before 2018 and after July 2026, from Destatis).
