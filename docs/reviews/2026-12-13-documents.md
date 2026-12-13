# Review: slice 2a, documents, payslips, contracts (2026-12-13)

Read only, branch `m2a-documents` against `origin/m1b-data`. Nothing was built or run; every finding is from reading the code. Paths are under `src/Gehalt/` unless they start with `tests/` or `base/`.

**What holds (checked, no finding):** every statement of the three areas names `user_id`; a file id of another person is "not found" (`FileStore.ReadSql` names the owner, `DocumentIntake.cs:20`); the observer takes the person from the base's file row, never from the client; the type is the base's sniffed `media_type`, not the declared one; the duplicate check and both unique keys are per person; the commit locks the document row, writes record, status and audit in the caller's one transaction; audit details carry kind and source only; one payslip per month is held by the services and by the table (`unique`, day-1 check); commit, review are possible only in `needs_review`; a committed or dismissed document cannot be dismissed.

## Findings

1. **A file deleted on the base's own door takes the document with it, silently.** `Migrations/005_documents.sql:7` (`file_id … on delete cascade`), `Logic/Documents/UploadObserver.cs:37` (`RemovedAsync` does nothing), `base/src/Base.Web/Files/FileServices.cs:163`.
   Request: the person deletes the file of a document through the base's `DeleteFile` (needs only a session, not `documents.write`). Result: for a day the document row points to a dead file (`ReadDocument` hands out a file id that is "not found"; a re-upload is refused as `document.duplicate`); then the purge removes the file row and the cascade removes the document, whatever its status, without `document.deleted`. A dismissed row is gone too, so "the same document is not found again" (ARCHITECTURE 2.2) no longer holds, and for 2c the `paperless_id` is free again. A viewer (no `documents.write`) can do this to their own documents. The cascade is what the plan asked for; the missing part is that nothing reacts to the delete. Certainty: **high** (mechanics), the weight is a decision.

2. **A refused upload looks like a saved one.** `Logic/Documents/UploadObserver.cs:25-34`, `base/src/Base.Web/Files/FileDoors.cs:229-234`.
   Request: `POST /files/upload` with key `gehaltdoc:payslip` and a duplicate, a text file, or by a viewer. Result: the observer deletes the file and only writes a log line; the door still answers `files.saved`. The person sees success, has no document and no file, and gets no `existing` id. The same for a fault in the observer (the base logs it, the file stays without a document). Certainty: **high** (mechanics); whether the upload page of a later slice checks the list afterwards is not in this slice.

3. **The review checks only the payslip when both parts are sent.** `Service/Documents/ReviewServices.cs:16-22`.
   Request: `PUT /api/documents/{id}/draft` on a contract document with `{ "payslip": {}, "contract": { "grossMonthly": 1e20, "note": "<very long>", "extras": [30 items] } }`. Result: the second arm of the switch matches, `DraftChecks.Check(ContractDraft)` never runs, the contract part is stored in `draft` as sent. The commit checks again (`ContractStateInput.Normalize`), so nothing wrong reaches `contract_states`; the draft column and `ReadDocument` carry unchecked values. Certainty: **high**, weight low.

4. **Draft extras are not checked on review at all.** `Data/Documents/DocumentRecords.cs:143`.
   Only the count (20) is checked; label and value of an extra may be any length or hold control characters until the commit refuses them. The person then gets the error at commit, not where they typed it. Certainty: **high**, weight low.

5. **Dismiss and delete are allowed while a document is `reading`.** `Service/Documents/DocumentServices.cs:60` and `:76`.
   Request: `POST …/dismiss` (or `DELETE`) while the runner of 2c reads the document. Result in 2a: `dismissed`, fine. In 2c a runner that writes `needs_review` without `where status = 'reading'` turns the dismissed document back into a waiting one. Nothing is wrong today; the runner of 2c must guard its status write, or `reading` leaves this list. Certainty: **medium** (depends on 2c).

6. **A replaced record leaves its old document `committed` with nothing behind it.** `Logic/Payslips/PayslipWriter.cs:17,33`, `Logic/Contracts/ContractWriter.cs:17,33`, `Logic/Documents/DocumentCommit.cs:45`.
   Request: commit document B with `replace: true` over the payslip made from document A. Result: the payslip's `document_id` moves to B; A stays `committed` (with `committed_at`) though no record names it. The same when `POST /api/payslips` with `replace: true` and no document replaces a committed one: `coalesce($19, document_id)` keeps the link to A although the values are now typed by hand. Certainty: **high** (mechanics), weight low; it needs a decision what A should say.

7. **`AddDocument` takes any file of the person, and `DeleteDocument` deletes it.** `Logic/Documents/DocumentIntake.cs:20`, `Service/Documents/DocumentServices.cs:78`.
   Request: `POST /api/documents` with the id of a file of the person that has another owner key (or none), then `DELETE /api/documents/{id}`. Result: a file that belongs to something else is soft-deleted. Today Gehalt stores no other files, so nothing breaks; the intake could ask for the `gehaltdoc:` key or an empty one. Certainty: **medium**.

8. **A cancelled upload leaves a file without a document.** `Logic/Documents/UploadObserver.cs:21`, `base/src/Base.Web/Files/FileDoors.cs:232`.
   The observer runs with the request's token after the file is committed; a cancel there is not caught by the base (by design), the file stays with its `gehaltdoc:` key, no document, no cleanup. A second upload works (no document has the hash), the first file stays as an orphan in the quota. Certainty: **medium**.

9. **The race answer of the duplicate has no `existing`.** `Logic/Documents/DocumentIntake.cs:36` (the same in `PayslipWriter.cs:45,58`, `ContractWriter.cs:45,57`).
   Two uploads of the same content at once: the loser gets `document.duplicate` without `fields.existing`, unlike the normal path (`:41`). Rare; a client that reads `existing` must cope with its absence. Certainty: **high**, weight low.

## Duplicated or dead code

10. The limits of a payslip and of a contract state stand twice: `DraftChecks` (`Data/Documents/DocumentRecords.cs:116-148`, own `Max`, own kind list at `:147`) and `PayslipInput.Normalize` / `ContractStateInput.Normalize` (`Max`, `MaxMoney`, `Kinds`). A change of one range will miss the other. Certainty: **high**.
11. `PayslipRows.OneSql` (`Data/Payslips/PayslipRecords.cs:91`) and `ContractRows.OneSql` (`Data/Contracts/ContractRecords.cs:82`) are used nowhere. `tests/Gehalt.Tests/DocumentIsolationTests.cs:28-29`: `pending` is only discarded. Certainty: **high**.
12. `PayslipWriter` and `ContractWriter` live in `Logic/Payslips` and `Logic/Contracts` but in the namespace `Gehalt.Documents` (`:7` in both). Certainty: **high**, a nit.

## Tests against their claims

13. `tests/Gehalt.Tests/DocumentServiceTests.cs:184-221` ("the observer path") calls `SavedAsync` by hand with a made-up `StoredFile`; no test goes through `POST /files/upload`, so the registration in `GehaltHost.cs` and the base calling the observer are covered only by `OfType<UploadObserver>().Single()`. The audit row `document.uploaded` of the observer path is not asserted either. Certainty: **high**.
14. Not tested: finding 1 (a base file deleted under a document), finding 3 (both parts in one review), a commit of a document whose kind is `pension_statement`/`other`, and that a role with `documents.write` but without `salary.write` is refused at the commit (the viewer of `:223-231` lacks both, so the manual check in `ReviewServices.cs:58` is never the reason). Certainty: **high**.
15. The isolation test (`tests/Gehalt.Tests/DocumentIsolationTests.cs`) covers every declared door and Ben naming Anna's file id; Ben reads only a waiting document of Anna, not the committed one. Same statement, so the weight is low. Certainty: **high**.

## Verification

Read only, by tracing the code of `m2a-documents` and its `base/` copy; nothing was built or run.

1. **CONFIRMED-BASE.** Traced: `/files` (on, `GehaltHost.cs:29`) lists every file of the person (`FileStore.ListSql`), `DeleteFile` soft-deletes, and `IFileObserver` is told only after the purge (`FilePurgeWorker.cs:40`), when the cascade has already removed the document; in the day between, `DocumentIntake.cs:25` still refuses a re-upload as a duplicate of a document whose file `FileStore.ReadSql` no longer finds, and no `document.deleted` is ever written. The cascade itself is what the plan asks for and is not the fault; the app cannot see the soft delete. Fix: base, `IFileObserver` gets a call at the soft delete (from `DeleteFile`, with the file id and the person), and Gehalt's `UploadObserver` then removes the document row with its audit row; whether a dismissed row should outlive its file (`file_id` nullable, `set null`) is a plan decision for the chief, not part of the fix. Test: upload, delete the file through the base's service, then the document is gone, `document.deleted` is there and the same bytes upload again.
2. **CONFIRMED-BASE.** Traced: `FileDoors.cs:229-234` answers `files.saved` after the observer has soft-deleted the file; an observer can only react, never refuse, so the plan's "refused → deleted, logged" cannot tell the person anything. Fix: base, a seam that lets an app refuse an upload for its owner key with its own code (run with `SaveFile`, in its transaction, so the door shows that code as the hint and stores nothing); `DocumentIntake` then runs there and the delete-again path in `UploadObserver` goes. Test: `POST /files/upload` with `gehaltdoc:payslip` and a duplicate returns the hint `document.duplicate`, no file row, no document.
3. **CONFIRMED** (low). Traced: `ReviewServices.cs:20` matches first when both parts are sent, the contract part is stored unchecked (`:39`); the body limit of 64 KB (`Service.cs:289`) and the commit's `Normalize` bound the damage, but the stated rule of `DraftChecks` is bypassed. Fix: `ReviewServices.cs` `Validate`: check every part that is there (both validators, first error), not the first arm only. Test: `PUT …/draft` on a contract document with `payslip: {}` and `contract.grossMonthly = 1e20` is `invalid` with field `grossMonthly`.
4. **REFUTED.** The person still gets the field error `extras` from the commit (`ContractRecords.cs:39`), nothing wrong is stored in `contract_states`, and the draft is bounded by the 64 KB body; a later error is not a wrong result.
5. **REFUTED.** Nothing is wrong in 2a (the finding says so); it is a note for the brief of 2c: the runner writes `needs_review` with `where status = 'reading'`.
6. **REFUTED.** A stays `committed` because it was committed; no read or write depends on a record naming it, and keeping the source link on a hand edit (`coalesce`) is the same behaviour as `PUT`; a decision, not a fault.
7. **REFUTED.** The plan gives `AddDocument` `{fileId, kind}` with the owner as the only condition; the file is the person's own, `DeleteDocument` says it deletes the file and is `Dangerous`, and the person can delete the same file on `/files` anyway.
8. **CONFIRMED** (low). Traced: the base passes the request's token after the file is committed and lets a cancel through (`FileDoors.cs:232`); a disconnect inside `UploadObserver.cs:21-33` leaves a live file with the `gehaltdoc:` key, no document, counted in the quota and never cleaned. Fix: `UploadObserver.SavedAsync` uses `CancellationToken.None` for its two short transactions (the file is stored, the work must end); it disappears altogether with the base seam of finding 2. Test: `SavedAsync` with an already cancelled token still makes the document (or deletes the refused file).
9. **REFUTED.** The loser of the race is refused correctly with `document.duplicate`; the transaction is aborted by the unique violation, so the id cannot be read there, and `existing` is an extra a client must treat as optional.
10. **REFUTED.** True as a fact, but every range is equal today (`Max` = `MaxMoney` = 1 000 000, years, hours, days, kinds), so no request gets a wrong answer; maintainability only.
11. **REFUTED.** True (`OneSql` has no user, `pending` is discarded), harmless; cleanup, not a fault.
12. **REFUTED.** A nit, no behaviour.
13. **REFUTED.** The test does what its name says and the registration is asserted through the container; the door calling its observers is the base's own test. The door test comes with the fix of finding 2.
14. **REFUTED** as a finding of its own. `DocumentKind.Known` has only payslip and contract, so a `pension_statement` document cannot exist; no role has `documents.write` without `salary.write` (`GehaltHost.cs:45-46`), so that case needs a made-up role; the tests for 1 and 3 belong to their fixes above.
15. **REFUTED.** The same statement (`where id = $1 and user_id = $2`) serves both statuses; nothing can differ.
