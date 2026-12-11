# Milestone 1: page drafts for the owner

The owner picks one of three drafts per page before slice 1c is built (DECISIONS 10). The drafts use only the family kit, so what is chosen can be built. German texts, made-up data (no real names, employers or amounts of real people). Accent: green, hue 160 (temporary, DECISIONS 12). Phone 375 px and computer, light and dark.

Made-up person for every draft: "Alex Beispiel", Softwareentwicklerin bei "Muster GmbH", Steuerklasse I, keine Kinder, gesetzlich versichert, 13 Gehälter, Jahresbrutto 2026: 68.900 €, Gehalt am 28., Firmenwagen nein, bAV 100 €/Monat. History: 2022 Einstieg 52.000 €, 2023 +6 %, 2024 Teamleitung 61.500 €, 2025 +5 %, 2026 +6,7 %.

## Places (menu): Übersicht · Rechner · Verlauf · Weitere Einkünfte · Einstellungen

## 1. Übersicht (`/`)

What it must show: the next salary (date, net, "berechnet"), this month gross and net, the year so far (gross, net, taxes, social insurance), a small hint when the rules of another tax year are used.

- **A · Karte oben:** a hero card "Nächstes Gehalt: Mo, 28. Dez · 3.412 € netto (berechnet)", below three numbers (Brutto Monat, Netto Monat, Abzüge %); then "Dieses Jahr bisher" as a values box.
- **B · Monate:** a bar chart of the twelve months (net, the 13th salary in November stands out), the current month highlighted; tapping a month opens its gross, net and source.
- **C · Liste:** plain rows: Nächstes Gehalt, Dieser Monat, Dieses Jahr, Letzte Änderung (from the history), each with its number on the right and a tag "berechnet".

## 2. Rechner (`/rechner`)

What it must show: the profile as a form (Jahresbrutto or Monatsbrutto, Gehälter pro Jahr, Steuerklasse, Kirche, Kinder, Krankenkasse/Zusatzbeitrag, Bundesland, bAV, Firmenwagen, Bonus, Monat des 13. Gehalts, Zahltag) and the result (Netto Monat, Netto Jahr, Lohnsteuer, Soli, Kirche, RV, AV, KV, PV, Arbeitgeberkosten), with "Regeln des Steuerjahres 2026".

- **A · Zwei Spalten:** form left, result right (on the phone: result as a sticky bar at the bottom, "Netto 3.412 €", opens the details).
- **B · Schritte:** the form in three folded groups (Gehalt, Steuer, Extras); the result as a card under each group change.
- **C · Ergebnis zuerst:** the result on top as a big number with a donut (Netto, Steuern, Sozialabgaben); "Angaben ändern" opens the form as a sheet.

## 3. Verlauf (`/verlauf`)

What it must show: the dated changes (event type, title, what changed), the timeline of gross and net per year, real change after prices (with the Destatis source line, DECISIONS 13), add/edit/delete a change.

- **A · Zeitleiste:** a vertical list of changes, newest first, each with its date, a tag (Gehalt, Steuer, Job …) and "+6,7 % brutto · +5,9 % netto · real +3,8 %".
- **B · Jahre:** a table per year (Brutto, Netto, Veränderung nominal, real), a line chart of gross and net above it; the changes as small marks on the chart.
- **C · Stufen:** salary levels as steps (each change of the contracted gross starts a level, "+3.900 €/Jahr, +6,7 %"), the other changes folded under their level.

## 4. Weitere Einkünfte (`/einkuenfte`)

What it must show: other regular income (type, label, monthly amount, valid from/to, counts toward personal income), add/edit/delete.

- **A · Liste:** rows with the amount right and "seit 01.2025" below; an add row.
- **B · Karten:** a card per income with its period as a small bar on a year line.
- **C · Tabelle:** a dense table with columns Art, Bezeichnung, Monat, von, bis.

## 5. Dialogs (one draft each, no choice needed)

- Änderung hinzufügen (sheet): date, type, title, note, then the profile form prefilled with the profile in force on that date.
- Änderung löschen (confirm): what happens to the later changes.

## Missing kit parts

Name any part the kit lacks (for example a sticky result bar on the phone, a step chart) in the report; it goes to the base chief (C-14).
