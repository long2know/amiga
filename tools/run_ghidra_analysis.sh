#!/usr/bin/env bash
# Reproduces analysis/: flatten the hunk executable, run Ghidra headless (68020), export pseudo-C,
# then annotate AmigaOS library calls and rebuild the hunk index.
#   GHIDRA_HOME  Ghidra 12.2+ install (default /config/tools/ghidra_12.2_PUBLIC)
#   JAVA_HOME    JDK 25+ (default /config/tools/jdk-25*)
# usage: tools/run_ghidra_analysis.sh [path/to/Colonization executable]
set -euo pipefail
cd "$(dirname "$0")/.."
EXE="${1:-assets/original/Colonization}"
GHIDRA_HOME="${GHIDRA_HOME:-/config/tools/ghidra_12.2_PUBLIC}"
export JAVA_HOME="${JAVA_HOME:-$(ls -d /config/tools/jdk-25* | head -1)}"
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
