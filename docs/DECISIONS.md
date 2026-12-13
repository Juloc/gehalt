# Decisions

One sentence each, with its reason. The scope decisions of the owner are in [SCOPE.md](SCOPE.md).

1. (2026-12-11) The app was made from base 2.0.0-dev.68 with `--head`, because that is the base the family works on now and the newest release tag (1.4.0) is far behind it.
2. (2026-12-11) Euro only in 1.0: the engine is German payroll and German occupational pensions are paid in euro, so no currency column and no rate table are needed.
3. (2026-12-11, changed 2026-12-12) The gross-to-net engine is ported unchanged with its reference tests, because FullWorth's engine and tests are proven and must not be rewritten from memory; it lives in the folder `src/Gehalt/Logic/Engine`, kept pure by a test, because base allows no library project under `src/` (SVC-01).
4. (2026-12-11) A tax year outside the table is never used silently; the result says which year's rules were used, because FullWorth clamped without telling.
5. (2026-12-11) One payslip per person and month (unique), because FullWorth let a second one for the same month in.
6. (2026-12-11) The pension policy number is sealed with the base's `SecretBox` and matched in memory, without a blind index, because a person has only a few contracts.
7. (2026-12-11) Gehalt writes nothing into Finanzen; it offers salary and pension values as capabilities and Finanzen reads them, because each app runs alone (CODE-01).
8. (2026-12-11) The browser build of the engine (FullWorth's Wasm) is not taken, because the base has no build step in the browser (CODE-06) and there is no public landing page.
9. (2026-12-11) The 13th salary is not guessed from June or November payments; the profile names its month, because FullWorth's guess was wrong for some employers.
10. (2026-12-11, owner) The pages of every milestone are first drafted three times per page and the owner picks one, as in Finanzen, because he decides the look.
11. (2026-12-11, owner) Text recognition (OCR) comes as an optional module of the base, not as a part of Gehalt, because receipts, the paper app and photos will need it too; Belege builds it (PdfPig and RapidOcrNet, the owner's choice in Belege) and hands it to the base; Gehalt waits for it in milestone 2.
12. (2026-12-11, owner) The green accent (hue 160) is temporary; the final colour is chosen later.
13. (2026-12-11) The consumer price index comes from Destatis GENESIS-Online under the "Datenlizenz Deutschland – Namensnennung – 2.0" (destatis.de, Copyright GENESIS-Online), which allows our use; every page that shows it carries the source line "Statistisches Bundesamt (Destatis), GENESIS-Online, Tabelle 61111-0001, Datenlizenz by-2-0, eigene Berechnung" with the data date.
14. (2026-12-11) Gehalt builds the read-only Paperless reader as a stopgap for the base and Belege takes it, and Belege builds the text recognition for the base and Gehalt takes it (agreed with the Belege chief), so each part is built once.
15. (2026-12-13) Reading and the checks of milestone 2 give codes and raw values, never text (I18N-01): warnings are `reading.*`, the change log has badge codes and raw values with a unit, the check against payslips gives figures; the page writes the words.
16. (2026-12-13) The explanation of a payslip's change measures the payout (what reaches the account), because the net alone leaves out the deductions between net and payout; what no field explains is one `other` row, so the rows add up to the cent.
17. (2026-12-13) A payslip period is the first of the month in the database; the ported parser still returns the last day as FullWorth's did (its tests keep their values) and the commit turns any day into its month.
18. (2026-12-13) The reading parsers differ from FullWorth where its rules read wrong values on realistic text (label line without an amount, dates read as money, the tail of a full date as the period, labels inside other labels, the legal form inside a word, `ab` inside a word, cents dropped, a yearly gross taken as monthly, any subsidy taken as the bAV share), because a wrong figure is worse than an empty field; a period given only as a range (`01.02.2026 - 28.02.2026`) is no longer read, a gap with a warning.
19. (2026-12-13) `DetectedLabels` of both parsers hold codes (`gross`, `valid_from`, ...) instead of German words, so a page translates them (I18N-01).
