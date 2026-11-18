# DscsaBridge

A .NET library and command-line tool for the receiving side of pharmaceutical supply chain data:

- **Reads true X12 EDI** from a drug wholesaler: the **810 invoice** and the **856 advance ship notice**, with full envelope validation (ISA/GS/ST control numbers and segment counts).
- **Writes the 997 functional acknowledgment** a trading partner expects back for every file.
- **Reads EPCIS 1.2** shipment data (the package-level serial numbers, lots and expirations required by the Drug Supply Chain Security Act), expanding cases into their packages.
- **Reconciles all three** product by product: billed vs. shipped quantities, serialized packages vs. shipped units, lots, expirations, PO numbers and invoice totals.
- **Records the delivery in a sample inventory database**, quarantining packages with traceability problems and flagging serial numbers received twice.
- **Writes outbound EPCIS** for transfers to another facility or returns, passing the lot history through.

It is aimed at custom-built inventory and receiving systems (public health agencies, institutional and correctional pharmacies, clinic networks) that need to plug into wholesaler EDI and DSCSA data without replacing the whole system.

> All sample data is fictional. This is a demonstration project, not certified DSCSA compliance software. See [Limitations](#limitations).

[![build](../../actions/workflows/build.yml/badge.svg)](../../actions/workflows/build.yml)

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Nothing else: the demo database is SQLite, created automatically.

```bash
git clone <this repo's URL>
cd DscsaBridge
dotnet test
```

Then run the whole demo against the sample files:

```bash
./scripts/demo.sh          # macOS / Linux / Git Bash
.\scripts\demo.ps1         # Windows PowerShell
```

Or run one command yourself:

```bash
dotnet run --project src/DscsaBridge.Cli -- reconcile \
  --invoice samples/discrepancies/invoice-810.edi \
  --asn     samples/discrepancies/ship-notice-856.edi \
  --epcis   samples/discrepancies/shipment-epcis.xml
```

That prints a product-by-product table and the four problems planted in that sample: a lot mismatch, a quantity billed but not shipped, a package with no serial data, and a wrong invoice total. `samples/README.md` describes each scenario.

### Opening it in an editor

- **Visual Studio 2026 or Rider:** open `DscsaBridge.slnx`.
- **VS Code:** open the folder and install the recommended extensions when prompted. The Run and Debug panel has launch configurations for both samples, and `Ctrl+Shift+B` builds.
- **Dev container / Codespaces:** `.devcontainer/` sets up .NET 10 for you.

## Commands

| Command | What it does |
|---|---|
| `parse <file>` | Reads an X12 file or an EPCIS file and prints its contents as JSON, including any envelope errors. |
| `reconcile --invoice F --asn F --epcis F [--json]` | Checks the three documents against each other. Exit code 0 means no errors, 2 means errors. |
| `ack <X12 file> [--control N] [--out F]` | Writes the 997 acknowledgment, rejecting transaction sets that failed validation with the right AK5 code. |
| `receive --invoice F --asn F --epcis F [--db F]` | Reconciles, then records the delivery in SQLite (default `inventory.db`) and prints stock on hand. |
| `transfer --epcis F --from-gln G --to-gln G --id ID [--serials a,b] [--out F]` | Writes an outbound EPCIS shipping document for packages you received. |

## Project layout

```
src/
  DscsaBridge.Core/        No dependencies beyond .NET itself
    X12/                   Parser + envelope checks, 810 and 856 readers, 997 writer
    Epcis/                 EPCIS reader and writer
    Gs1/                   GTIN, SGTIN, GLN and NDC helpers
    Reconciliation/        The three-way check and a text report
  DscsaBridge.Inventory/   Sample SQLite store (schema.sqlite.sql)
  DscsaBridge.Cli/         The dscsa-bridge command-line tool
tests/DscsaBridge.Tests/   xUnit tests, run against the sample files
samples/                   Fictional deliveries: clean/ and discrepancies/
sql/sqlserver/schema.sql   The same inventory model for SQL Server
tools/generate_samples.py  Regenerates the samples with consistent check digits and counts
scripts/                   demo.sh and demo.ps1
```

## How it works

**X12.** The parser reads the delimiters from the fixed-width ISA segment rather than assuming `*` and `~`, so it handles whatever a partner sends, with or without line breaks. It checks what a translator would: SE segment counts, ST/SE, GS/GE and ISA/IEA control numbers, and group and transaction counts. Problems are collected rather than thrown, because the 997 has to report them back. Elements are indexed the way implementation guides number them (`segment[2]` is IT102).

**EPCIS.** A wholesaler's EPCIS file typically contains the manufacturer's commissioning events (each package's lot and expiration, in ILMD), aggregation events (packages packed into a case, identified by an SSCC) and a shipping event that lists the cases. The reader follows the cases down to individual packages (SGTINs) and attaches each package's lot and expiration.

**Matching NDCs to GTINs.** Invoices and ship notices use the 11-digit NDC. A package barcode carries a GTIN, which contains the 10-digit NDC without hyphens. Going from 10 to 11 digits depends on whether the NDC was 4-4-2, 5-3-2 or 5-4-1, which the GTIN does not say. The reconciler uses the NDC from EPCIS master data when it is present; otherwise it tries all three 11-digit forms and accepts the one that appears on the invoice or ship notice.

**Reconciliation rules.** Billing problems (quantity billed differs from shipped, wrong invoice total, PO mismatch) mark the delivery for review but leave stock usable. Traceability problems (missing or extra serial data, lot or expiration mismatch, unknown GTIN) also quarantine the affected packages, since a dispenser should not use product whose DSCSA data does not match.

## Working on it

- `dotnet test` runs everything. Tests use the files in `samples/`, so a change to the samples shows up as test failures.
- To add a scenario, edit `tools/generate_samples.py`, run `python tools/generate_samples.py`, and add tests for the new expectations.
- Every push and pull request runs the build, the tests and the demo on Linux and Windows (`.github/workflows/build.yml`).
- Good next steps: allowances and charges (SAC) on the 810, the 850 purchase order and 855 acknowledgment, EPCIS 2.0 JSON-LD, an AS2 or SFTP transport, and a SQL Server implementation of the inventory store using `sql/sqlserver/schema.sql`.

## Limitations

- This is a demonstration built from public standards (ASC X12 4010 structure, GS1 EPCIS 1.2 and the GS1 US DSCSA guideline's event shapes). Real trading partners publish their own implementation guides, and an integration should be tested against their actual files.
- It is not certified or validated DSCSA compliance software and is not affiliated with any wholesaler, GS1 or the FDA.
- Quantities are compared in units of one serialized package (unit of measure EA).

## License

MIT. See [LICENSE](LICENSE).
