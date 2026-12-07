#!/usr/bin/env bash
# Stop hook: build + test JobWatcher.Backup before Claude finishes.
# Exit 2 blocks the stop and sends stderr back to Claude to fix.
cd "${CLAUDE_PROJECT_DIR:-$(git rev-parse --show-toplevel)}" || exit 0
cat > /dev/null # hook input (unused)

# Nothing relevant changed in the working tree: skip (keeps plain chat replies fast).
if [ -z "$(git status --porcelain -- JobWatcher.Backup JobWatcher.Backup.Tests Directory.Build.props BannedSymbols.txt)" ]; then
  exit 0
fi

if ! out=$(dotnet build JobWatcher.Backup.Tests -nologo -v q 2>&1); then
  { echo "dotnet build failed:"; echo "$out" | grep -E "error|warning" | sort -u | head -40; } >&2
  exit 2
fi
if ! out=$(dotnet test JobWatcher.Backup.Tests --no-build -nologo 2>&1); then
  { echo "dotnet test failed:"; echo "$out" | tail -60; } >&2
  exit 2
fi
exit 0
