# Sample files

All data here is made up. Product names are real drug names for readability, but every NDC, GTIN,
lot, serial number, GLN and company is fictional. The GLNs use GS1's documentation company prefix (0614141).

Each folder is one delivery from a wholesaler to a pharmacy: an invoice (X12 810), an advance ship
notice (X12 856) and the EPCIS file with the package-level serial data DSCSA requires.

| Product (fictional NDC) | GTIN | Notes |
|---|---|---|
| Amoxicillin 500 mg, 100 ct (99999-0101-01) | 00399999101011 | Has EPCIS product master data |
| Lisinopril 10 mg, 90 ct (99999-0202-09) | 00399999020299 | Has EPCIS product master data |
| Ondansetron 4 mg ODT, 30 ct (09998-0303-30) | 00399980303301 | No master data, so the NDC is worked out from the GTIN |

## `clean/`

Everything agrees: PO-1001, invoice INV-50001 for $262.50, ship notice ASN-70001,
and 9 serialized packages (3 + 4 + 2) packed in one case.

## `discrepancies/`

PO-1002, invoice INV-50002, ship notice ASN-70002, with four deliberate problems:

1. **Wrong lot (amoxicillin).** The ship notice says lot LOTA1; the EPCIS data says LOTA9. The packages are quarantined.
2. **Billed more than shipped (lisinopril).** Invoiced 5, shipped 4. A billing problem; the 4 packages that arrived can be used.
3. **Missing serial data (ondansetron).** 2 shipped, but EPCIS covers only 1. That package is usable once checked; the other cannot be dispensed until the supplier sends its data.
4. **Invoice total is wrong.** TDS says $279.00 but the lines add up to $275.00.

The files were produced by a small generator so every check digit, segment count and total is consistent.
