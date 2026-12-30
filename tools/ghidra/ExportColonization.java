// Post-analysis: decompile every function, grouped per hunk, plus an index CSV and string table.
// Args: <output dir>
import ghidra.app.decompiler.*;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.mem.*;
import ghidra.program.model.symbol.*;
import ghidra.program.model.data.StringDataInstance;
import java.io.*;
import java.nio.file.*;
import java.util.*;

public class ExportColonization extends GhidraScript {
    @Override
    public void run() throws Exception {
        Path out = Path.of(getScriptArgs()[0]);
        String title = getScriptArgs().length > 1 ? getScriptArgs()[1] : "Colonization (Amiga AGA)";
        Files.createDirectories(out.resolve("decompiled"));
        DecompInterface di = new DecompInterface();
        di.openProgram(currentProgram);
        Map<String, PrintWriter> files = new TreeMap<>();
        PrintWriter idx = new PrintWriter(Files.newBufferedWriter(out.resolve("functions.csv")));
        idx.println("address,hunk,name,size_bytes,callers,callees,strings");
        int ok = 0, fail = 0;
        FunctionIterator it = currentProgram.getFunctionManager().getFunctions(true);
        while (it.hasNext() && !monitor.isCancelled()) {
            Function f = it.next();
            MemoryBlock b = currentProgram.getMemory().getBlock(f.getEntryPoint());
            String hunk = b == null ? "unknown" : b.getName();
            PrintWriter w = files.computeIfAbsent(hunk, k -> {
                try {
                    PrintWriter p = new PrintWriter(Files.newBufferedWriter(out.resolve("decompiled").resolve(k + ".c")));
                    p.println("/* Ghidra 12.2 pseudo-C for " + k + " of " + title + ". Not original source. */");
                    return p;
                } catch (IOException e) { throw new UncheckedIOException(e); }
            });
            Set<String> strs = new TreeSet<>();
            for (Address a : f.getBody().getAddresses(true)) {
                for (Reference r : getReferencesFrom(a)) {
                    Data d = getDataAt(r.getToAddress());
                    if (d != null && d.hasStringValue()) strs.add(String.valueOf(d.getValue()).replace("\"", "'").replace("\n", "\\n"));
                }
            }
            DecompileResults res = di.decompileFunction(f, 60, monitor);
            w.println("\n/* ===== " + f.getName() + " @ " + f.getEntryPoint() + " (" + f.getBody().getNumAddresses() + " bytes) ===== */");
            if (!strs.isEmpty()) w.println("/* strings: " + String.join(" | ", strs).replace("*/", "* /") + " */");
            if (res != null && res.decompileCompleted()) { w.println(res.getDecompiledFunction().getC()); ok++; }
            else { w.println("/* decompilation failed: " + (res == null ? "null" : res.getErrorMessage()) + " */"); fail++; }
            idx.printf("%s,%s,%s,%d,%d,%d,\"%s\"%n", f.getEntryPoint(), hunk, f.getName(), f.getBody().getNumAddresses(),
                f.getCallingFunctions(monitor).size(), f.getCalledFunctions(monitor).size(), String.join(" | ", strs).replace("\"", "'"));
        }
        for (PrintWriter p : files.values()) p.close();
        idx.close();
        PrintWriter sw = new PrintWriter(Files.newBufferedWriter(out.resolve("strings.tsv")));
        sw.println("address\treferences\tvalue");
        for (Data d : currentProgram.getListing().getDefinedData(true)) {
            if (!d.hasStringValue()) continue;
            int refs = 0; for (Reference r : getReferencesTo(d.getAddress())) refs++;
            sw.println(d.getAddress() + "\t" + refs + "\t" + String.valueOf(d.getValue()).replace("\n", "\\n").replace("\t", "\\t"));
        }
        sw.close();
        println("decompiled ok=" + ok + " failed=" + fail);
    }
}
