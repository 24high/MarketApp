#!/usr/bin/env bash
# Erzeugt selbstenthaltende Pakete je Plattform unter ./publish/<rid>/.
# Der Nutzer braucht kein installiertes .NET; die Datenbank legt die Anwendung beim ersten Start an.
set -euo pipefail

RIDS=("${@:-linux-x64}")

for rid in "${RIDS[@]}"; do
  echo "== Veröffentliche für $rid"
  dotnet publish src/Marketwatch.App/Marketwatch.App.csproj \
    --configuration Release \
    --runtime "$rid" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    --output "publish/$rid"
done

echo
echo "Fertig. Ergebnis:"
du -sh publish/* 2>/dev/null || true
