import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import java.math.BigInteger;

public class PopulousSetup extends GhidraScript {
    public void run() throws Exception {
        var memory = currentProgram.getMemory();
        currentProgram.getProgramContext().setValue(currentProgram.getRegister("A4"),
            memory.getMinAddress(), memory.getMaxAddress(), BigInteger.valueOf(0x7ab96));
        for (long pc = 0x5e7c8; pc <= 0x73ac8; pc += 2) {
            Address entry = toAddr(pc);
            if (pc != 0x5e7c8 && pc != 0x70f38 && pc != 0x6c25e &&
                (getShort(entry) != 0x4e55 || getShort(entry.add(2)) > 0)) continue;
            addEntryPoint(entry);
            disassemble(entry);
            createFunction(entry, null);
        }
    }
}
