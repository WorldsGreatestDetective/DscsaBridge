# Runs every command against the sample files. Usage (from the repo folder): .\scripts\demo.ps1
Set-Location (Join-Path $PSScriptRoot '..')

New-Item -ItemType Directory -Force -Path out | Out-Null
Remove-Item -ErrorAction SilentlyContinue out/inventory.db

dotnet build src/DscsaBridge.Cli --verbosity quiet
if ($LASTEXITCODE -ne 0) { exit 1 }

$cli   = @('run', '--project', 'src/DscsaBridge.Cli', '--no-build', '--')
$clean = @('--invoice', 'samples/clean/invoice-810.edi', '--asn', 'samples/clean/ship-notice-856.edi', '--epcis', 'samples/clean/shipment-epcis.xml')
$bad   = @('--invoice', 'samples/discrepancies/invoice-810.edi', '--asn', 'samples/discrepancies/ship-notice-856.edi', '--epcis', 'samples/discrepancies/shipment-epcis.xml')

function Step($title) { Write-Host "`n==== $title ====`n" -ForegroundColor Cyan }

Step '1. Reconcile a delivery where everything agrees'
dotnet @cli reconcile @clean

Step '2. Reconcile a delivery with problems (exit code 2 is expected)'
dotnet @cli reconcile @bad

Step '3. Send back a 997 acknowledgment for the invoice'
dotnet @cli ack samples/clean/invoice-810.edi

Step '4. Receive both deliveries into a SQLite inventory (out/inventory.db)'
dotnet @cli receive @clean '--db' 'out/inventory.db'
dotnet @cli receive @bad '--db' 'out/inventory.db'

Step '5. Transfer two packages to another facility (out/transfer-epcis.xml)'
dotnet @cli transfer '--epcis' 'samples/clean/shipment-epcis.xml' '--serials' 'A10001,A10002' `
    '--from-gln' '0614141000029' '--to-gln' '0614141000036' '--id' 'XFER-1' '--out' 'out/transfer-epcis.xml'

Write-Host "`nDone. Open out/inventory.db in any SQLite viewer to look at the tables."
