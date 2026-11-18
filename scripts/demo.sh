#!/usr/bin/env bash
# Runs every command against the sample files. Usage: ./scripts/demo.sh
set -uo pipefail
cd "$(dirname "$0")/.."

mkdir -p out
rm -f out/inventory.db

dotnet build src/DscsaBridge.Cli --verbosity quiet || exit 1
run() { dotnet run --project src/DscsaBridge.Cli --no-build -- "$@"; }

step() { printf '\n==== %s ====\n\n' "$1"; }

step "1. Reconcile a delivery where everything agrees"
run reconcile --invoice samples/clean/invoice-810.edi --asn samples/clean/ship-notice-856.edi --epcis samples/clean/shipment-epcis.xml

step "2. Reconcile a delivery with problems (exit code 2 is expected)"
run reconcile --invoice samples/discrepancies/invoice-810.edi --asn samples/discrepancies/ship-notice-856.edi --epcis samples/discrepancies/shipment-epcis.xml

step "3. Send back a 997 acknowledgment for the invoice"
run ack samples/clean/invoice-810.edi

step "4. Receive both deliveries into a SQLite inventory (out/inventory.db)"
run receive --invoice samples/clean/invoice-810.edi --asn samples/clean/ship-notice-856.edi --epcis samples/clean/shipment-epcis.xml --db out/inventory.db
run receive --invoice samples/discrepancies/invoice-810.edi --asn samples/discrepancies/ship-notice-856.edi --epcis samples/discrepancies/shipment-epcis.xml --db out/inventory.db

step "5. Transfer two packages to another facility (out/transfer-epcis.xml)"
run transfer --epcis samples/clean/shipment-epcis.xml --serials A10001,A10002 \
    --from-gln 0614141000029 --to-gln 0614141000036 --id XFER-1 --out out/transfer-epcis.xml

printf '\nDone. Open out/inventory.db in any SQLite viewer to look at the tables.\n'
