"""Stage pinned, self-hosted Amiga WASM dependencies. No game media is copied."""
import hashlib
import io
from pathlib import Path
import tarfile
import urllib.request


def package(name, checksum):
    url = f"https://registry.npmjs.org/@emulatorjs/{name}/-/{name}-4.2.3.tgz"
    with urllib.request.urlopen(url, timeout=90) as response:
        data = response.read()
    if hashlib.sha256(data).hexdigest() != checksum:
        raise ValueError(f"Unexpected digest for {name}")
    return tarfile.open(fileobj=io.BytesIO(data), mode="r:gz")


root = Path(__file__).resolve().parents[1] / "src/Colonization.Web/wwwroot/populous/runtime"


def write(name, data):
    path = root / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)


with package("emulatorjs", "8033a18a3398cae5efd7a4c12a633b10672435977290959633d671365b589639") as app:
    write("LICENSE.txt", app.extractfile("package/LICENSE").read())
    for name in ("loader.js", "compression/extract7z.js", "version.json"):
        write(name, app.extractfile("package/data/" + name).read())
    write("emulator.min.css", app.extractfile("package/data/emulator.css").read())
    scripts = ("emulator", "nipplejs", "shaders", "storage", "gamepad", "GameManager", "socket.io.min", "compression")
    bundle = b"\n;\n".join(app.extractfile(f"package/data/src/{s}.js").read() for s in scripts)
    # Keep development hosts offline too, instead of polling the upstream CDN on localhost.
    write("emulator.min.js", bundle.replace(b"this.checkForUpdates();", b"void 0;"))

with package("core-puae", "ed5c8159c5a6a989c56ca9d121dc33decda1cd6517e9683dbe760b9e2df921c7") as core:
    for name in ("puae-wasm.data", "puae-legacy-wasm.data", "reports/puae.json"):
        write("cores/" + name, core.extractfile("package/" + name).read())
