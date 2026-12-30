"""Stage the self-hosted Amiga emulator. No game media or Kickstart ROMs are inputs."""

import hashlib
import io
from pathlib import Path
import re
import tarfile
import urllib.request


ROOT = Path(__file__).resolve().parents[1] / "src/Colonization.Web/wwwroot/emulator/runtime"
VERSION = "4.2.3"
PUAE = "https://raw.githubusercontent.com/EmulatorJS/libretro-uae/2245d3443cc12447c2c36c591ec50d6ed934fe69"
AROS = "https://raw.githubusercontent.com/aros-development-team/AROS/a23e5989468199e8976fb50ff0b20e37338cabc5"


# PUAE 2245d34's automatic hard-drive setup traps in this WASM build. A .uae
# config can mount the same three volumes directly. Let EmulatorJS unpack ZIPs:
# PUAE's extractor loses nested files unless the ZIP lists explicit directories.
AMIGA = rb"""    async mountAmiga(data) {
        const manager = this.gameManager;
        const name = this.getBaseFileName(true);
        if (/\.(hdf|iso|chd)$/i.test(name)) {
            this.fileName = name;
            manager.FS.writeFile("/" + name, data, { canOwn: true });
            return;
        }
        // Blob URLs and download endpoints may lack the extension PUAE needs.
        if (!/\.zip$/i.test(name) && this.compression.isCompressed(data) !== "zip") {
            // The floppy build predates EmulatorJS's setupCoreSettingFile callback.
            manager.writeFile("/home/web_user/retroarch/userdata/config/PUAE/PUAE.opt", this.getCoreSettings());
            this.fileName = /\.(adf|m3u)$/i.test(name) ? name : "disk.adf";
            manager.writeFile("/" + this.fileName, data);
            return;
        }

        const contents = await this.checkCompression(data, "Extracting WHDLoad install");
        const files = Object.entries(contents)
            .map(([name, bytes]) => [name.replaceAll("\\", "/").replace(/^(\.\/)+/, ""), bytes])
            .filter(([name]) => !name.endsWith("/") && !/(^|\/)(\.|__MACOSX\/)/i.test(name));
        const slave = files.find(([name, bytes]) => /\.slave$/i.test(name) && bytes.length);
        if (!slave) throw new Error("No installed WHDLoad slave found");

        const folder = slave[0].slice(0, slave[0].lastIndexOf("/") + 1);
        let hasData = false, hasLoad = false;
        for (const [name, bytes] of files) {
            if (!name.startsWith(folder)) continue;
            const path = name.slice(folder.length);
            if (!path || path.startsWith("/") || path.includes("\0")) throw new Error("Invalid ZIP path");
            manager.writeFile("/WHDGame/" + path, bytes);
            if (/^data\//i.test(path)) hasData = true;
            if (/^load$/i.test(path)) hasLoad = true;
        }
        // The helper executes DH0:load before falling back to its icon picker.
        // Never interpolate a user-supplied filename into an AmigaDOS command.
        if (!hasLoad) {
            manager.writeFile("/WHDGame/game.slave", slave[1]);
            manager.writeFile("/WHDGame/load", "C:WHDLoad game.slave PRELOAD" + (hasData ? " DATA=data" : "") + "\n");
        }

        const response = await this.downloadFile("whdload.zip", null, false, { responseType: "arraybuffer", method: "GET" });
        if (response === -1) throw new Error("WHDLoad helper unavailable");
        const helper = await this.checkCompression(new Uint8Array(response.data), "Preparing WHDLoad");
        if (!helper["C/WHDLoad"] || !helper["S/Startup-Sequence"]) throw new Error("Invalid WHDLoad helper");
        for (const [name, bytes] of Object.entries(helper)) {
            if (!name.endsWith("/")) manager.writeFile("/WHDLoad/" + name, bytes);
        }
        // Only make firmware already supplied by the user available to the slave.
        for (const rom of ["kick33180.A500", "kick34005.A500", "kick40063.A600", "kick40068.A1200", "kick40068.A4000"]) {
            if (manager.FS.analyzePath("/" + rom).exists) {
                manager.writeFile("/WHDLoad/Devs/Kickstarts/" + rom, manager.FS.readFile("/" + rom));
            }
        }
        manager.mkdir("/data/saves/WHDSaves");
        this.fileName = "WHDInstall.uae";
        manager.writeFile("/" + this.fileName,
            'filesystem2=rw,WHDLoad:WHDLoad:"/WHDLoad/",5\n' +
            'filesystem2=rw,WHDSaves:WHDSaves:"/data/saves/WHDSaves/",-128\n' +
            'filesystem2=rw,DH0:Game:"/WHDGame/",0\n');
    }
"""


def download(url, digest):
    with urllib.request.urlopen(url, timeout=90) as response:
        data = response.read()
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f"Unexpected SHA-256 digest for {url}")
    return data


def package(name, version, digest):
    url = f"https://registry.npmjs.org/@emulatorjs/{name}/-/{name}-{version}.tgz"
    return tarfile.open(fileobj=io.BytesIO(download(url, digest)), mode="r:gz")


def bundle(app):
    # Use loader.js order. The npm source distribution has no prebuilt JS bundle.
    scripts = ("emulator", "nipplejs", "shaders", "storage", "gamepad", "GameManager", "socket.io.min", "compression")
    source = b"\n;\n".join(app.extractfile(f"package/data/src/{s}.js").read() for s in scripts)

    # PUAE's hardfile and CD workers return void, not the integer assumed by
    # Emscripten's dynCall_ii. Calling the typed table entry handles both ABIs.
    hook = b"    initGameCore(js, wasm, thread) {"
    start = source.index(hook) + len(hook)
    source = source[:start] + b"""
        if (this.config.threads && this.getCore() === "puae") {
            const entry = "var result=(a1=>dynCall_ii(ptr,a1))(arg);";
            const glue = typeof js === "string" ? js : new TextDecoder().decode(js);
            if (!glue.includes(entry)) return this.startGameError("Unexpected PUAE worker version");
            js = glue.replace(entry, "var result=wasmTable.get(ptr)(arg)??0;");
        }
""" + source[start:]

    # The hidden disk menu otherwise tries to select a playlist entry before
    # EmulatorJS has initialized its settings. Our DF0 control owns disk swaps.
    source = source.replace(b"if (this.gameManager.getDiskCount() > 1) {",
                            b"if (this.config.buttonOpts.diskButton.visible !== false && this.gameManager.getDiskCount() > 1) {")
    start = source.index(b"    downloadRom() {")
    source = source[:start] + AMIGA + source[start:]
    start = source.index(b'                if (["arcade", "mame"].includes(this.getCore(true)))')
    source = source[:start] + b"""                if (this.getCore() === "puae") {
                    this.mountAmiga(new Uint8Array(data)).then(resolve, error => this.startGameError(error.message));
                    return;
                }
""" + source[start:]

    # Don't contact upstream for updates on localhost or fall back to an unpinned core.
    start = source.index(b"    checkForUpdates() {")
    end = source.index(b"    versionAsInt(ver)", start)
    source = source[:start] + b"    checkForUpdates() {}\n" + source[end:]
    start = source.index(b"            if (res === -1) {", source.index(b'const corePath = "cores/"'))
    end = source.index(b"            gotCore(res.data);", start)
    return source[:start] + b"""            if (res === -1) {
                this.startGameError(this.localization("Error downloading core") + " (" + filename + ")");
                return;
            }
""" + source[end:]


def main():
    files = {"NOTICE.txt": Path(__file__).with_suffix(".NOTICE.txt").read_bytes()}
    with package("emulatorjs", VERSION, "8033a18a3398cae5efd7a4c12a633b10672435977290959633d671365b589639") as app:
        files["LICENSE.txt"] = app.extractfile("package/LICENSE").read()
        for name in ("loader.js", "version.json", "compression/extract7z.js", "compression/extractzip.js"):
            files[name] = app.extractfile("package/data/" + name).read()
        files["emulator.min.css"] = app.extractfile("package/data/emulator.css").read()
        files["emulator.min.js"] = bundle(app)

    # 4.2.2/3 trap in floppy_close_redirect on disk eject. 4.2.1 handles
    # floppies correctly but does not boot the WHDLoad filesystem reliably.
    for version, folder, digest in (
        (VERSION, "cores/", "ed5c8159c5a6a989c56ca9d121dc33decda1cd6517e9683dbe760b9e2df921c7"),
        ("4.2.1", "floppy/", "c0880daba4745487f35c9652b6c43ac4a302d12ce822f3cc6b9ea9c02881afb1"),
    ):
        with package("core-puae", version, digest) as core:
            names = ["puae-wasm.data", "puae-legacy-wasm.data", "reports/puae.json"]
            if version == VERSION:
                names += ["puae-thread-wasm.data", "puae-thread-legacy-wasm.data"]
            for name in names:
                files[folder + name] = core.extractfile("package/" + name).read()

    # Upstream ships its helper ZIP as an xxd -i array (retrodep/WHDLoad_cmaker.sh).
    helper = download(f"{PUAE}/retrodep/WHDLoad_files.zip.c", "63ebf968e33f322d77005d8a8bd732f2474591e023f91bcb516fc48111298e24")
    files["whdload.zip"] = bytes(int(value, 16) for value in re.findall(rb"0x([0-9a-f]{2})", helper))

    files["LICENSE-PUAE.txt"] = download(f"{PUAE}/COPYING", "dcc100d4161cc0b7177545ab6e47216f84857cda3843847c792a25289852dcaa")
    files["LICENSE-AROS.txt"] = download(f"{AROS}/LICENSE", "825705f4b1240cf5b88f44ac745dc9d9ebaa71ac087e53bbd69a1c3064ceb9c8")
    files["LEGAL-AROS.txt"] = download(f"{AROS}/LEGAL", "e4de7b47f775d91810f6f2a1c04fd9af8b722ab4328f67cd0616cce5901b3f39")

    for name, data in files.items():
        path = ROOT / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)


if __name__ == "__main__":
    main()
