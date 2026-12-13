# Review: pension projection engine (slice 3b step 1)

Date 2026-12-13. Read only: nothing built, nothing run. Branch `m3b-projection`.
Files: `src/Gehalt/Logic/Engine/Pension/PensionProjection.cs` (PP), `PensionProjectionModels.cs` (PM),
`PensionVariants.cs` (PV), `tests/Gehalt.Engine.Tests/PensionProjectionTests.cs` (PT).

## What holds

- PP equals FullWorth's calculator line for line (only namespace, doc text, interface removed).
- PV equals FullWorth's store logic minus space, membership and FX. Cost choice, paid-up rule, annuity
  factor (capital / 10 000 x factor, unrounded capital, rounded once), the three blockers and their order,
  the cause and the guard are unchanged.
- PT: the 7 calculator tests are identical to FullWorth :17-151, all numbers the same. The variant cases
  use FullWorth's facts and expected numbers. Dropped: missing rate (FX) and non-member (service), as planned.
- No rule changed against FullWorth without a reason. All findings below except 8 and 9 are inherited
  from FullWorth, the port carried them over faithfully. The numbers in the examples are computed by hand.

## Findings

1. **The same-money guard throws on valid data.** PV:70-81. `sameMoney` compares starting capital,
   monthly contribution and horizon, but not the paying months. Today 2026-12-13, retirement 2056-07-01,
   both sides 10 000 balance, 100 a month, cost 0.5 %. Left pays without end (354 payments), right has
   `ValidUntil` 2028-12-13 (24 payments). All checks are equal, so `sameMoneySameAssumptions` is true,
   the capital differs by tens of thousands, and `Compare` throws `InvalidOperationException`
   (a 500 in step 2). Expected: `different_assumptions`. Certainty: high.

2. **Cause `none` with an annuity delta.** PV:109-115, PV:248. A contract without an annuity factor adds
   nothing to `AnnuityFactors`. Left: contract A (1 000, 50 a month, factor 30) plus B (2 000, 288 a
   month, no factor). Right: C (3 000, 338 a month, factor 30). Both sets are {30}, capital delta 0,
   but the left annuity covers only A's capital, so the annuity delta is clearly not zero. Result:
   cause `[none]`, `SameMoneySameAssumptions` true. `none` is documented as "the delta is zero".
   Certainty: high.

3. **A contribution that ends and has a successor is projected as no contribution.** PV:195-209, 357-364.
   `Running` takes only the row in force today. Row 1: 100 a month until 2026-12-31. Row 2: 120 a month
   from 2027-01-01. Today 2026-12-13: paying months = MonthsBetween(13 Dec, 31 Dec) = 0, row 2 is never
   read. With 10 000 balance at 5 % until 2056-07-01 the result is about 42 000 instead of about 137 000,
   and `EmployeeContributionsAhead` is 0. The same holds for a first row that starts next month.
   Certainty: high for the behaviour, medium that it is unwanted (the inventory says "after ValidUntil
   growth without contributions").

4. **`already_due` for a contract that is not due yet.** PV:186-191, PP:119-125. Whole months only:
   today 2026-12-13, retirement 2027-01-01 gives 0 months, so the blocker is `already_due`, which PM:86
   describes as "in the past: in or past payout". The date is 19 days ahead. This hits every contract in
   its last part month. Retirement date equal to today also gives `already_due` (that one is fine).
   Certainty: high.

5. **Comparing a mixed side with itself names a cause.** PV:75, 109, 382-383. `Single` needs at most one
   value per side. Left and right the same request with two contracts, costs 0.5 % and 1.5 %: `sameCosts`
   is false, so the cause is `[costs]` with delta 0. Two different annuity factors (25 and 30) give
   `[guarantee]` with delta 0. Two different own retirement dates give `[different_assumptions]`.
   Certainty: high for the behaviour, medium that it matters.

6. **`investment_concept` is in effect dead.** PV:111-113, 370-377, PM:246-252. It needs `sameMoney`, same
   costs, same guarantee and a delta that is not zero. With the same money and costs the capital delta is
   0 (else the guard throws), so the branch is reached only through finding 2 or a rounding cent. Then it
   would label an annuity-factor gap as a fund difference. `BavAllocationFacts` and `Funds` are loaded and
   carried for this alone. No test covers it (PT:456 always passes no allocations), nor did FullWorth's.
   Certainty: medium.

7. **A cost that ends inside the horizon is charged to the end.** PV:298, 211-213. Cost 1.0 % with
   `AppliesUntilDate` 2027-06-30, horizon 354 months: the 1.0 % is taken off the return for all 29.5
   years. 10 000 at 5 % gives about 31 800 instead of about 42 000. The error is on the careful side.
   Certainty: high for the behaviour, medium that it is unwanted.

8. **A paid-up contract still gets contributions by default.** PV:195-197. The paid-up rule filters
   costs only. Status `paid_up`, a contribution row without `ValidUntil`, default request
   (`ContinueContributions` true): 100 a month is projected for the whole horizon. PM:36-37 calls the
   projection without contributions "the honest reading for a paid_up contract", but nothing enforces it.
   It depends on step 2 or slice 3a closing the row when the status changes. Certainty: medium.

9. **Order of rows changed quietly.** PV:133. FullWorth sorted by the database's collation, the port
   sorts by `StringComparer.Ordinal`: a provider starting with an umlaut or a lowercase letter now comes
   after "Z". Only the order of the rows, no number. Certainty: high, weight low.

10. **Overflow on a far retirement date.** PV:126, 171, PP:55-59. The return is bounded, the date is not.
    Request with return 100 % and a retirement date 90 years ahead, balance 10 000: 10 000 x 2^90 is
    larger than `decimal` can hold, so `OverflowException` instead of an error code. Certainty: medium
    (not run).

11. **Month ends.** PP:119-125. Today 2027-01-31, `ValidUntil` or retirement 2027-02-28: 0 months, though
    a full calendar month lies between. Arrangements often end on a month end, so on the 31st one
    payment is lost (100 a month: 100 less paid in). Certainty: high for the number, weight low.

12. **Tests missing for the edges above.** PT has no case for: retirement equal to today, retirement in
    the same part month (4), `ValidUntil` with a successor (3), a current snapshot without a balance
    (PV:180, `no_balance` although an older snapshot has one), an explicit selection of a terminated
    contract (PV:148, it is projected), and the cause `investment_concept` (6). `A_projection_writes_nothing`
    (PT:149) can no longer fail: the facts are immutable records. Certainty: high.

## Not found

No dead code beyond finding 6. No duplicated logic inside the area. No private data in the four files.

## Verification

Date 2026-12-13. Read only: code traced by hand, nothing built or run. PV/PP/PM/PT as above, FW = FullWorth `PensionProjectionStore.cs`. 8 confirmed, 4 refuted.

1. **CONFIRMED.** A (no end) against B (`ValidUntil` 2028-12-13), both 10 000 / 100 / 0.5 %: `Running` gives 100 on both sides, 354 = 354 months, `sameMoney` and `sameCosts` true, paying months 354 against 24, so PV:78 throws (inherited, FW same). Fix: PV `Side` gets the contribution plan per month of the horizon (sum of all contracts per month index, built where `payingMonths` is known) and `sameMoney` compares that list instead of `Round(MonthlyContribution)`; unequal gives `different_assumptions`. Test: the input above, expect no exception, cause `[different_assumptions]`, `SameMoneySameAssumptions` false.
2. **CONFIRMED.** A (factor 30) + B (no factor) against C (factor 30): both factor sets are {30} (PV:248 skips B), capital delta 0, left annuity counts only A's capital, result `[none]` with a clear annuity delta and `SameMoneySameAssumptions` true (inherited). Fix: PV `Cause`, before the investment branch: `if (causes.Count == 0 && Math.Abs(annuityDelta) > RoundingTolerance) causes.Add(BavDeltaCause.Guarantee);` (same money and costs, so only the factor cover can move the annuity). Test: the three contracts above with one cost and one retirement date, expect `[guarantee]` and `AnnuityDelta != 0`.
3. **CONFIRMED.** Row 1 until 2026-12-31, row 2 from 2027-01-01: `Running` (PV:357) returns row 1, `MonthsBetween(13 Dec, 31 Dec)` = 0, PV:211 projects 0 paying months, row 2 is never read; `EmployeeContributionsAhead` 0. Future rows are valid data (FW `PensionStore.cs` :751 "an arrangement that has not started yet"), so this is wrong for the user, not a rule (inherited). Fix: PV `Build` projects in pieces: for each month of the horizon take `Running(rows, id, today.AddMonths(m))`, group equal months into segments, call `Calculator.Project` per segment and sum the contributions ahead per segment (this also gives the per-month plan that fix 1 needs). Test: the two rows above, 10 000 at 5 % to 2056-07-01: expected = `Project(10 000, 120, 354, 5, 0)` shape with the first month per the rows, `EmployeeContributionsAhead` > 0; a second case with a first row starting next month.
4. **CONFIRMED.** Today 2026-12-13, retirement 2027-01-01: PP:122-123 gives 1 - 1 = 0, PV:187 blocks with `already_due` ("in the past", PM:86) and drops the balance from the totals although the date is 19 days ahead (inherited). Fix: PV:187 `if (retirement.Value <= today)` for `already_due`; with 0 whole months the contract is projected (`Project` returns the balance untouched, PP:51). Test: retirement 2027-01-01 gives one included row with `ProjectedCapital` = balance, `MonthsToRetirement` 0, no blocker; retirement = today stays `already_due`.
5. **REFUTED.** The trace is right (`Single` is false for a side with two costs), but it needs a selection compared with itself, the deltas shown are 0, and `Single` is strict on purpose: a mixed side has no single cost, and loosening it to set equality would let the guard at PV:78 throw for equal sets with different weights. No wrong number, no fix needed; a route-level "both sides are the same request" check is optional.
6. **REFUTED as its own defect.** The analysis is right (with same money, costs and factors the delta is 0, so PV:111 is reached only through finding 2's input), but the one wrong result is finding 2's and its fix closes it. Afterwards the branch and `BavAllocationFacts` are unreachable; removing them changes the plan's cause list (M3.md slice 3b), so that is a question for the plan owner, not a bug.
7. **CONFIRMED.** Cost 1.0 % with `AppliesUntilDate` 2027-06-30 passes PV:298 (>= today) and PV:211-213 charges it for all 354 months: 10 000 x 1.04^29.5 = about 31 800 against about 42 000; no comment or test names this as a rule (inherited). Fix: with the segment loop of fix 3, compute `Costs(facts.Costs, contract, today.AddMonths(m))` per segment so an ended row drops out; `CostsApplied` stays today's figure, and `costPercents` takes every segment's value so `sameCosts` stays true to the money. Test: 10 000, 5 %, cost 1.0 % until 2027-06-30: expected = `Project(Project(10 000, 0, 6, 5, 1), 0, 348, 5, 0)`.
8. **CONFIRMED.** Status `paid_up`, open contribution row, default request: PV:195 reads only `ContinueContributions`, so 100 a month is projected to retirement, against PM:161 ("takes no contribution"); status and contribution rows are independent fields, nothing closes the row (also in FW :246, so inherited after all). Fix: PV:195 `request.ContinueContributions && contract.Status != BavContractStatuses.PaidUp`. Test: `Contract(status: "paid_up")` with `Contribution(id, 100)`: `EmployeeContributionsAhead` 0 and `ProjectedCapital` = `Project(balance, 0, months, 5, 0)`.
9. **REFUTED.** Only the order of rows, no number; and FullWorth's database is `postgres:18-alpine` without a locale setting (FW `docker-compose.yml` :27), whose default collation sorts by code point, so the order did not change in practice (taken from the image's known behaviour, not run). A German sort belongs to the page that shows the list.
10. **CONFIRMED, weight low.** Return 100 % (inside the accepted bound, PV:126), retirement 90 years ahead, balance 10 000: PP:59 reaches 10 000 x 2^90 = 1.2e31 > `decimal.MaxValue` 7.9e28, `decimal` throws `OverflowException`, no error code; a mistyped stored retirement year plus a high return breaks the whole "all contracts" projection (inherited). Fix: PV `Project` and `Compare` catch `OverflowException` from `Build` and return a new code `BavProjectionErrors.OutOfRange` (`"out_of_range"`, PM). Test: that request returns `Error == "out_of_range"`, `Projection` null, no exception.
11. **REFUTED.** Whole months only is the stated rule (PP:115-118) and fixed by a test (PT:128: 15 Jan to 14 Feb is 0); the month-end case is the same rule, limited to one payment, on the careful side, and only on days 29 to 31. Changing it would change a FullWorth convention the plan says to keep ("every convention comment kept").
12. **CONFIRMED (test gaps, no wrong number by itself).** PT's list (PT:168-415) has none of the named cases, and `Dump` in `A_projection_writes_nothing` compares immutable records, so it cannot fail. Fix: the tests named under 1, 2, 3, 4, 7, 8 and 10, plus: current snapshot with `Balance` null gives `no_balance`; an explicitly selected `terminated` contract is projected (pins PV:148). The writes-nothing test can stay; its real version is step 2's row-count test.

Order to build: 3 and 7 together (one segment loop), then 1 on top of it; 2, 4, 8, 10 are one-liners.
