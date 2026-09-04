#!/usr/bin/env bash
# PreToolUse-Hook: prueft vor jedem "git commit" Formatierung und Tests.
# Blockiert den Commit (Exit 2), wenn eine der Pruefungen fehlschlaegt.
set -uo pipefail

payload="$(cat)"
command_line="$(printf '%s' "$payload" | python3 -c 'import json,sys
try:
    print(json.load(sys.stdin).get("tool_input", {}).get("command", ""))
except Exception:
    print("")' 2>/dev/null)"

case "$command_line" in
  *"git commit"*) ;;
  *) exit 0 ;;
esac

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root" || exit 0

echo "[pre-commit] dotnet format --verify-no-changes" >&2
if ! format_output="$(dotnet format --verify-no-changes 2>&1)"; then
  {
    echo "Commit blockiert: 'dotnet format --verify-no-changes' ist fehlgeschlagen."
    echo "Bitte 'dotnet format' ausfuehren und die Aenderungen mit committen."
    echo "$format_output" | tail -30
  } >&2
  exit 2
fi

echo "[pre-commit] dotnet build --warnaserror" >&2
if ! build_output="$(dotnet build --warnaserror --nologo 2>&1)"; then
  {
    echo "Commit blockiert: der Build ist fehlgeschlagen."
    echo "$build_output" | grep -E "error|Fehler" | head -30
  } >&2
  exit 2
fi

echo "[pre-commit] dotnet test" >&2
if ! test_output="$(dotnet test --nologo --no-build 2>&1)"; then
  {
    echo "Commit blockiert: mindestens ein Test ist rot."
    echo "$test_output" | grep -E "Fehler|error|Failed|Assert" | head -30
  } >&2
  exit 2
fi

echo "[pre-commit] alle Pruefungen gruen" >&2
exit 0
