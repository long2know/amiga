#!/usr/bin/env bash
# Reproduces analysis/: flatten the hunk executable, run Ghidra headless (68020), export pseudo-C,
# then annotate AmigaOS library calls and rebuild the hunk index.
#   GHIDRA_HOME  Ghidra 12.2+ install
#   JAVA_HOME    JDK 25+ install
# usage: tools/run_ghidra_analysis.sh [path/to/Colonization executable]
set -euo pipefail
cd "$(dirname "$0")/.."
EXE="${1:-assets/original/Colonization}"
: "${GHIDRA_HOME:?Set GHIDRA_HOME to the Ghidra installation directory}"
: "${JAVA_HOME:?Set JAVA_HOME to the JDK installation directory}"
for tool in "$GHIDRA_HOME/support/analyzeHeadless" "$JAVA_HOME/bin/java"; do
  if [[ ! -x "$tool" ]]; then
    echo "Missing executable: $tool" >&2
    exit 1
  fi
done
export PATH="$JAVA_HOME/bin:$PATH"
mkdir -p analysis
python3 tools/hunk_flatten.py "$EXE" analysis/Colonization.flat.bin analysis/hunkmap.json
rm -rf analysis/ghidra-project analysis/decompiled && mkdir -p analysis/ghidra-project
"$GHIDRA_HOME/support/analyzeHeadless" analysis/ghidra-project Colonization \
  -import analysis/Colonization.flat.bin -loader BinaryLoader -loader-baseAddr 0x10000 \
  -processor 68000:BE:32:MC68020 -scriptPath tools/ghidra \
  -preScript AmigaHunkSetup.java analysis/hunkmap.json analysis/hunkmap_seeds.txt \
  -postScript ExportColonization.java "$PWD/analysis" > analysis/ghidra.log 2>&1
grep 'decompiled ok' analysis/ghidra.log
python3 tools/annotate_amiga_calls.py analysis/decompiled
python3 tools/hunk_index.py
