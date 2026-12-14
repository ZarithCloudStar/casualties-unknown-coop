"""Assemble a fresh Coop4 ZIP using only the common runtime files from the baseline."""
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile, ZIP_DEFLATED
import sys

repo = Path(__file__).resolve().parents[1]
dist = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("F:/cu-port/dist")
version = "5.5.8-Coop4"
notes = repo / "docs" / "安装教程.txt"
output = dist / f"CasualtiesUnknownCoop-{version}.zip"
ship = repo / "build/coop4-ShipFullgame"
dll = "BepInEx/plugins/Together/CasualtiesMP.dll"
assert (ship / "errors.log").stat().st_size == 0
assert (ship / "BuildInfo.cs").read_text().count(version) == 3
shared = {".doorstop_version", "doorstop_config.ini", "winhttp.dll", "steam_appid.txt",
          "opus.dll", "BepInEx/plugins/CUCoreLib.dll", "BepInEx/patchers/TogetherAutoUpdaterPatcher.dll"}
shared.update("BepInEx/plugins/Together/" + name + ".dll" for name in
              ("K4os.Compression.LZ4", "LiteEntitySystem", "LiteNetLib", "OpusSharp.Core",
               "RefMagic", "System.Runtime.CompilerServices.Unsafe", "opus"))
with ZipFile(dist / "CasualtiesUnknownCoop-5.5.8-Coop3.zip") as base:
    shared.update(p for p in base.namelist() if p.startswith("BepInEx/core/") and p.endswith(".dll"))
    assert shared.issubset(base.namelist())
    assert base.read("BepInEx/plugins/CUCoreLib.dll") == (repo/"libs/dlls/CUCoreLib/CUCoreLib.dll").read_bytes()
    patcher = repo / "build/cusave-Coop4-patcher-ShipFullgame/TogetherAutoUpdaterPatcher.dll"
    assert patcher.is_file()
    with ZipFile(output, "x", compression=ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(shared):
            payload = patcher.read_bytes() if name == "BepInEx/patchers/TogetherAutoUpdaterPatcher.dll" else base.read(name)
            archive.writestr(name, payload)
        archive.write(ship / "CasualtiesMP.dll", dll)
        archive.write(notes, notes.name)
with ZipFile(output) as archive:
    assert archive.testzip() is None
    assert set(archive.namelist()) == shared | {dll, notes.name}
    assert not any("cusave" in name.lower() or "Assembly-CSharp" in name for name in archive.namelist())
    assert archive.read(dll) == (ship / "CasualtiesMP.dll").read_bytes()
    print(len(archive.namelist()), "entries verified")
(dist / notes.name).write_bytes(notes.read_bytes())
digest = sha256(output.read_bytes()).hexdigest()
output.with_suffix(".sha256.txt").write_text(f"{digest}  {output.name}\n", encoding="ascii")
print(output, output.stat().st_size, digest)


