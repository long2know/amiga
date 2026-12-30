// Pre-analysis: names hunk blocks, pins SAS/C A4 small-data base, seeds functions.
// Args: <hunkmap.json> <seeds.txt>
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.lang.Register;
import ghidra.program.model.mem.*;
import ghidra.program.model.symbol.SourceType;
import java.math.BigInteger;
import java.nio.file.*;
import java.util.*;
import java.util.regex.*;

public class AmigaHunkSetup extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        String map = Files.readString(Path.of(args[0]));
        Matcher m = Pattern.compile("\"index\": (\\d+),\\s*\"type\": \"(\\w+)\",\\s*\"addr\": \"0x([0-9a-f]+)\"").matcher(map);
        Memory mem = currentProgram.getMemory();
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        long dataStart = -1;
        List<long[]> hunks = new ArrayList<>();
        List<String> htypes = new ArrayList<>();
        while (m.find()) {
            hunks.add(new long[]{Integer.parseInt(m.group(1)), Long.parseLong(m.group(3), 16)});
            htypes.add(m.group(2));
        }
        for (int i = 0; i < hunks.size(); i++) {
            Address a = sp.getAddress(hunks.get(i)[1]);
            MemoryBlock b = mem.getBlock(a);
            if (b == null) continue;
            if (!b.getStart().equals(a)) { mem.split(b, a); b = mem.getBlock(a); }
            b.setName(String.format("hunk%02d_%s", hunks.get(i)[0], htypes.get(i)));
            boolean code = htypes.get(i).equals("CODE");
            b.setExecute(code); b.setWrite(!code);
            if (!code) dataStart = hunks.get(i)[1];
            createLabel(a, String.format("hunk%02d_start", hunks.get(i)[0]), true, SourceType.USER_DEFINED);
        }
        // SAS/C: lea DATA+0x8000,a4 in startup (observed at hunk00+0x08)
        Register a4 = currentProgram.getRegister("A4");
        long a4v = dataStart + 0x8000;
        currentProgram.getProgramContext().setValue(a4, mem.getMinAddress(), mem.getMaxAddress(), BigInteger.valueOf(a4v));
        println("A4 pinned to 0x" + Long.toHexString(a4v));
        createLabel(sp.getAddress(a4v), "__A4_base", true, SourceType.USER_DEFINED);
        int n = 0;
        for (String line : Files.readAllLines(Path.of(args[1]))) {
            if (line.isBlank()) continue;
            Address a = sp.getAddress(Long.decode(line.trim()));
            disassemble(a);
            if (getFunctionAt(a) == null && createFunction(a, null) != null) n++;
        }
        println("seeded functions: " + n);
        setAnalysisOption(currentProgram, "Decompiler Parameter ID", "true");
    }
}
