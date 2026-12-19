"""Assemble a fresh Coop ZIP using only the common runtime files from the baseline."""
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile, ZIP_DEFLATED
import sys

repo = Path(__file__).resolve().parents[1]
dist = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("F:/cu-port/dist")
version = "5.5.9-Coop1"
notes = repo / "docs" / "安装教程.txt"
output = dist / f"CasualtiesUnknownCoop-{version}.zip"
ship = repo / "build/coop4-ShipFullgame"
dll = "BepInEx/plugins/Together/CasualtiesMP.dll"
patcher = repo / "build/autoupdate-patcher-ShipFullgame/TogetherAutoUpdaterPatcher.dll"
patcher_entry = "BepInEx/patchers/TogetherAutoUpdaterPatcher.dll"
if not __debug__:
    raise RuntimeError("Release verification requires Python assertions")
for folder in (ship, patcher.parent):
    assert (folder / "errors.log").stat().st_size == 0
assert (ship / "BuildInfo.cs").read_text(encoding="utf-8-sig").count(version) == 3
assert f"V1.1.0_MPv{version}" in notes.read_text(encoding="utf-8-sig")
assert patcher.stat().st_size > 0
shared = {".doorstop_version", "doorstop_config.ini", "winhttp.dll", "steam_appid.txt",
          "opus.dll", "BepInEx/plugins/CUCoreLib.dll", patcher_entry}
shared.update("BepInEx/plugins/Together/" + name + ".dll" for name in
              ("K4os.Compression.LZ4", "LiteEntitySystem", "LiteNetLib", "OpusSharp.Core",
               "RefMagic", "System.Runtime.CompilerServices.Unsafe", "opus"))
baseline = dist / "CasualtiesUnknownCoop-5.5.8-Coop4.zip"
if not baseline.exists():
    baseline = dist.parent / "rollback" / baseline.name
if sha256(baseline.read_bytes()).hexdigest() != "dadcca4789904642b2e7a4682716a9a31d69f40a643c71b116154c71eb11f9d0":
    raise ValueError("Unknown runtime baseline")
with ZipFile(baseline) as base:
    assert len(base.namelist()) == 28 and base.testzip() is None
    assert version.encode("utf-16le") in (ship/"CasualtiesMP.dll").read_bytes()
    shared.update(p for p in base.namelist() if p.startswith("BepInEx/core/") and p.endswith(".dll"))
    assert shared | {dll, notes.name} == set(base.namelist())
    assert base.read("BepInEx/plugins/CUCoreLib.dll") == (repo/"libs/dlls/CUCoreLib/CUCoreLib.dll").read_bytes()
    with ZipFile(output, "x", compression=ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(shared):
            payload = patcher.read_bytes() if name == patcher_entry else base.read(name)
            archive.writestr(name, payload)
        archive.write(ship / "CasualtiesMP.dll", dll)
        archive.write(notes, notes.name)
with ZipFile(output) as archive:
    assert len(archive.namelist()) == 28 and archive.testzip() is None
    assert set(archive.namelist()) == shared | {dll, notes.name}
    assert not any("cusave" in name.lower() or "Assembly-CSharp" in name for name in archive.namelist())
    assert archive.read(dll) == (ship / "CasualtiesMP.dll").read_bytes()
    assert archive.read(patcher_entry) == patcher.read_bytes()
    assert archive.read(notes.name) == notes.read_bytes()
    print(len(archive.namelist()), "entries verified")
(dist / notes.name).write_bytes(notes.read_bytes())
digest = sha256(output.read_bytes()).hexdigest()
output.with_suffix(".sha256.txt").write_text(f"{digest}  {output.name}\n", encoding="ascii")
print(output, output.stat().st_size, digest)


