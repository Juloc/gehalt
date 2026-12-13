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
15. (2026-12-13) The 2027 tax row keeps the 2026 tariff, allowances and childless care surcharge until the Einkommensteuerreformgesetz 2027 and the PNOG are promulgated, because the BMF tells employers to keep PAP 2026 and the app should match real payslips; the row is updated once the laws are out.
24. (2026-12-13) Income tax is rounded down to the full euro, not to cents, because §32a Abs. 1 Satz 6 EStG and the PAP say so.
25. (2026-12-13) Tax class III gets the single Sonderausgaben-Pauschbetrag of 36 €, not 72 €, because §39b Abs. 2 Satz 5 Nr. 2 EStG names only §10c Satz 1.
26. (2026-12-13) Child allowance units count the full allowance in classes I-III, half in class IV and nothing in V and VI, because §51a Abs. 2a EStG and the PAP (MZTABFB) do.
27. (2026-12-13) The bAV limits (8 % and 4 % of the pension ceiling) cover the employer's and the employee's contributions together, the employer's first, because §3 Nr. 63 EStG and §1 Abs. 1 Nr. 9 SvEV say "insgesamt".
28. (2026-12-13) The Vorsorgepauschale has the 12 % minimum (cap 1,900 €, class III 3,000 €) up to 2025 and the unemployment part within the 1,900 € cap from 2026, because §39b Abs. 2 Satz 5 Nr. 3 EStG gives both.
29. (2026-12-13) The engine never fills in an empty tax year from a clock, and the first page or service that calls it sets `TaxYear` to the year of today, because an empty year takes the newest seeded row, which can be next year's.
