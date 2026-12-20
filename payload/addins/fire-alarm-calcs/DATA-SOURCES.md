# Fire alarm calcs: data sources

All read 2026-12-20 with WebSearch/WebFetch/curl of public files (no browser). "Verified" = read in the text itself.

## 1. NEC Chapter 9 Table 8, DC resistance at 75 C, uncoated copper

Source read: NFPA 70 **2017** edition, Chapter 9 Table 8, page 70-689, public PDF copy hosted for a course:
https://lorisweb.com/CMGT235/DIS26/Chapter%209%20NEC%202017%20Table%208.pdf
Header text: "Table 8 Conductor Properties ... Direct-Current Resistance at 75°C (167°F)". Footer: "2017 Edition NATIONAL ELECTRICAL CODE 70–689".
Note 2 quote: "Equation for temperature change: R 2 = R 1 [1 + α (T 2 - 75)], where α cu = 0.00323, αAL = 0.00330 at 75°C."

| AWG | Stranding | Uncoated Cu ohm/km | Uncoated Cu ohm/kFT | (Coated ohm/kFT) |
|---|---|---|---|---|
| 18 | 1 (solid) | 25.5 | 7.77 | 8.08 |
| 18 | 7 | 26.1 | 7.95 | 8.45 |
| 16 | 1 (solid) | 16.0 | 4.89 | 5.08 |
| 16 | 7 | 16.4 | 4.99 | 5.29 |
| 14 | 1 (solid) | 10.1 | 3.07 | 3.19 |
| 14 | 7 | 10.3 | 3.14 | 3.26 |
| 12 | 1 (solid) | 6.34 | 1.93 | 2.01 |
| 12 | 7 | 6.50 | 1.98 | 2.05 |

Exact 2017 row text (18 solid): "18 0.823 1620 1 — — 1.02 0.040 0.823 0.001 25.5 7.77 26.5 8.08 42.0 12.8".

2020 / 2023: zing2 reproduction (https://zing2.app/api/pdf/table?slug=nec-ch9-table-8-properties&nec=2020 and `&nec=2023`) gives identical ohm/kFT values (7.77, 7.95, 4.89, 4.99, 3.07, 3.14, 1.93, 1.98); both PDFs have the same body text. zing2 shows ohm/kFT only, no ohm/km, and the PDF does not print the edition (it is a URL parameter). So the 2020/2023 ohm/kFT values are a third-party reproduction; the 2020/2023 ohm/km values are unverified (expected unchanged).
Isolite voltage-drop sheet (Rev 20230912, https://isolite.com/downloads/ISOLITE-VOLTAGE-DROP-TABLE-8-METHOD.pdf) also lists "#12 6530 1.93".

## 2. NFPA 72 secondary power (24 h + 5 min, 15 min voice, battery margin)

NFPA free read-only access needs an NFPA login: not used. Read instead:
- (a) NFPA's own public First Draft working document for the 2022 edition, FR-5186 on 10.6.7.2 (shows 2019 text with markup), dated July 2019:
  https://www.nfpa.org/api/files?path=%2Ffiles%2FAboutTheCodes%2F72%2F72_A2021_SIG_FUN_FD_prelimFR.pdf (pp. 30-31)
- (b) NFPA 72-2019 sample pages (annex) at normsplash: https://www.normsplash.com/Samples/NFPA/155219674/NFPA-72-2019-en-2.pdf

| Rule | 2019 section | 2022 section | Status |
|---|---|---|---|
| 24 h quiescent + 5 min all alarm NAs | 10.6.7.2.1 | 10.6.7.2.1 (FR keeps number) | 2019 text verified via (a); 2022 final unverified |
| EVACS: 24 h + 15 min at max connected load | 10.6.7.2.1.2 | 10.6.7.2.1.1 (FR renumber) | 2019 verified via (a); 2022 final unverified |
| In-building MNS: 24 h + 15 min | 10.6.7.2.1.7 | 10.6.7.2.1.6 (FR) | as above |
| Battery margin | 10.6.7.2.1.1: 20 percent | 10.6.7.2.3: correction factor 1.25 | 2019 verified via (a)+(b); 2022 is first-draft text only |

Quotes from (a):
- 10.6.7.2.1: "The secondary power supply for the protected premises shall have sufficient capacity to operate the system under quiescent load (system operating in a nonalarm condition) for a minimum of 24 hours and, at the end of that period, shall be capable of operating all alarm notification appliances used for evacuation or to direct aid to the location of an emergency for 5 minutes, unless otherwise permitted or required by 10.6.7.2.1.1 through 10.6.7.2.2."
- 10.6.7.2.1.2 (EVACS): "...capable of operating the system under quiescent load for a minimum of 24 hours and then shall be capable of operating the system during a fire or other emergency condition for a period of 15 minutes at maximum connected load."
- Margin, 2019 text (struck in the FR): "As a minimum, battery calculations shall include a minimum 20 percent safety margin above the calculated amp-hour capacity required". Replacement text (FR): "Battery ... apply a correction factor of 1.25 for aging to ensure the battery can meet its current demand at the end of service life." Committee statement: "The Technical Committee revises the text for derating batteries (10.6.7.2.3) to apply a minimum 1.25 correction factor".
- (b) 2019 annex: "A.10.6.7.2.1.1 The 20-percent safety margin is intended to ..." (confirms 2019 number).

Plain answer: the margin IS in the code text (not only annex) in 2019 (20 %, 10.6.7.2.1.1). For 2022 we only read the first draft (1.25 factor at 10.6.7.2.3); trade sources (theplatformfire.com, open-exam-prep.com) say 2022 uses 1.25, but none quoted the final 2022 text.

## 3. HCAI PIN 63 (California)

URL: https://hcai.ca.gov/document/pin-63-fire-alarm-voltage-drop-and-testing (PDF; header still OSHPD). "PIN: 63 ... Effective: 4/28/2016", signed Paul Coleman.
- "All fire alarm drawings submitted for approval shall include calculations demonstrating that the voltage at each notification appliance does not fall below its listed minimum nameplate voltage. For the purpose of voltage drop calculations, the voltage applied to the notification appliance circuit shall be assumed to be the control unit's output voltage with a fully depleted battery."
- 10 % rule: "An additional 10% spare capacity shall be provided for visible notification device circuits to account for the potential of adding visible notification appliances in the future to accommodate hearing impaired employee(s)."
- 20.4 V: "For a typical control panel that has a nominal output voltage of 24 VDC, the output voltage when operating on a fully depleted battery would typically be 20.4 VDC. ... This would typically be 16.0 VDC."

| Line | Value |
|---|---|
| a) Panel output, depleted battery | 20.4 VDC |
| b) Min appliance listed voltage | 16.0 VDC |
| c) Max drop, present design (a-b) | 4.4 VDC |
| d) 10% spare for future | 0.4 VDC |
| e) Max drop (c-d) | 4.0 VDC |
| f) Panel voltage at test | 24.0 VDC |
| h) Min EOL voltage at test (f-e) | 20.0 VDC |

Field test: furthest appliance; "Remove the end-of-line appliance, keeping the wiring intact."

## 4. Worked NAC voltage-drop example

Puyallup permits.puyallupwa.gov/Portal/Permit/GetFile/140131: HTTP 403 to WebFetch and curl (HTML returned). Not read. Search snippet only: "Starting Calculation Voltage: 20.4", "Min. Operational Voltage: 16" (unverified). Portland ME permit PDFs: connection timed out. Maker manual found (EST iO64 Technical Reference, Appendix B worksheet, manualslib 2366509 p.225): blank worksheet, "Panel voltage 19.8 V", no numbers.

Usable worked example (engineering problem site, not a maker): https://engineersuniverse.com/problems/nac-voltage-drop-distributed-devices
Inputs: start 20.4 V, min 16.0 V, 8 horn/strobes x 0.15 A, 8 segments x 60 ft (480 ft), 14 AWG solid at **2.57 ohm/kft** and 16 AWG at **4.02 ohm/kft** (one conductor; these are ~20-25 C values, NOT Table 8 at 75 C). Round trip = 2 x length.

| Wire | Method | Drop V | Last device V | >= 16.0? |
|---|---|---|---|---|
| 14 AWG | segment-by-segment | 1.67 | 18.7 | yes |
| 14 AWG | end-of-line (1.20 A x 960 ft) | 2.96 | 17.4 | yes |
| 16 AWG | segment-by-segment | 2.60 | 17.8 | yes |
| 16 AWG | end-of-line | 4.63 | 15.8 | no |

Recompute check: EOL 14 AWG = 1.20 x 960 x 2.57/1000 = 2.961 V; segment 14 AWG = (1.20+1.05+...+0.15 = 5.40 A) x 0.3084 ohm = 1.665 V.

## 5. Worked battery calculation

Maker manuals read (all blank worksheets, no example numbers):
- Fire-Lite MS-2 & MS-4 Series Manual, P/N 51512:G2, 10/18/2011 (manualslib 461631 p.49): "Required Alarm Time (for 5 min., enter 0.084, for 10 min., enter 0.168)"; "Multiply the sum by the derating factor of 1.2 to calculate the proper battery size (in AH)."
- Mircom FA-102T Appendix B (manualslib 836945 p.18): "Multiply (C) by 1.20 to derate battery." "Use 0.084 for five minutes of alarm".
- Silent Knight 5496, P/N 151276 (manualslib 3026408 p.8): worksheet G = E x F, I = E x H, J = G + I; blank.

Worked example with numbers (third-party guide, cites NFPA 72-2019): https://www.firealarmguy.net/resources/downloads/FA_Battery_Calculation_Guide.pdf

| Example | I standby | t standby | I alarm | t alarm | C base | x margin | C req | Pick |
|---|---|---|---|---|---|---|---|---|
| A horn/strobe | 0.205 A | 24 h | 1.27 A | 0.083 h | 5.03 Ah | 1.2 | 6.04 Ah | 7 Ah |
| B voice | 0.365 A | 24 h | 6.05 A | 0.25 h | 10.27 Ah | 1.2 | 12.32 Ah | 18 Ah |

Quote A: "C_base = 0.205×24 + 1.27×0.083 = 4.92 + 0.105 ≈ 5.03 Ah; C_req = 1.2×5.03 ≈ 6.04 Ah → select 7 Ah."
Note: makers use 0.084 h for 5 min, this guide 0.083 h; tests should allow both or use 5/60.

## Unverified
- NEC 2020/2023 Table 8 from the code text itself (only zing2's ohm/kFT reproduction; ohm/km for 2020/2023 not read).
- NFPA 72-2022 final section numbers and the 1.25 factor wording (only the 2019 first-draft FR-5186 read; NFPA login not used).
- NFPA 72-2025: a search snippet says voice battery capacity is in 10.6.7.2.3/10.6.7.2.4; not read.
- Puyallup permit calc (403) and Portland ME calcs (timeout): numbers not read.
- No maker (System Sensor/Notifier/Edwards/Silent Knight) worked NAC example or filled battery example found; examples 4 and 5 are third-party.

## Wire table used by the add-in (machine-read by WireTableTests)
NEC Chapter 9 Table 8, uncoated copper, 75 C, 2017 edition public copy (section 1 above). "stranded" = the 7-strand row.
The test fails if `src/FireAlarmCalcs.Core/WireTable.cs` differs from any line below.
<!-- wire-table -->
| Wire | ohm/1000 ft | ohm/km |
|---|---|---|
| 18 AWG solid | 7.77 | 25.5 |
| 18 AWG stranded | 7.95 | 26.1 |
| 16 AWG solid | 4.89 | 16.0 |
| 16 AWG stranded | 4.99 | 16.4 |
| 14 AWG solid | 3.07 | 10.1 |
| 14 AWG stranded | 3.14 | 10.3 |
| 12 AWG solid | 1.93 | 6.34 |
| 12 AWG stranded | 1.98 | 6.50 |
<!-- /wire-table -->
