"""Only local inputs. Build, test and create exclusive, versioned archives."""
from pathlib import Path
import hashlib, io, os, re, subprocess, sys, zipfile

ROOT=Path(__file__).resolve().parents[1]
DIST=Path("F:/cu-port/dist")
BASE=DIST/"CasualtiesUnknownCoop-5.5.8-Coop3.zip"
BASE_HASH="e92a68c8329c850009684ada271c674091948f14cdecdac9fda8d78fba666e51"
SINGLE="CasualtiesUnknownCuSave-1.0.0.zip"
BOTH="CasualtiesUnknownCoop-5.5.8-Coop4.zip"
HASHFILE="CuSave-1.0.0-Coop4.sha256.txt"
OUT=ROOT/"build/cusave-Coop4-ShipFullgame"
ABI="BepInEx/plugins/CuSave.Contracts.dll"
PLUGIN="BepInEx/plugins/CuSave/CuSave.dll"
COOP="BepInEx/plugins/Together/CasualtiesMP.dll"
PATCHER="BepInEx/patchers/TogetherAutoUpdaterPatcher.dll"
DOC="CuSave-1.0.0.md"
NOTES="Coop-5.5.8-Coop4.md"
COMMON={".doorstop_version","doorstop_config.ini","winhttp.dll","steam_appid.txt","opus.dll","BepInEx/plugins/CUCoreLib.dll"}
COMMON.update("BepInEx/core/"+name+".dll" for name in (
    "0Harmony","0Harmony20","BepInEx","BepInEx.Harmony","BepInEx.Preloader","HarmonyXInterop","Mono.Cecil",
    "Mono.Cecil.Mdb","Mono.Cecil.Pdb","Mono.Cecil.Rocks","MonoMod.RuntimeDetour","MonoMod.Utils"))
COMMON.update("BepInEx/plugins/Together/"+name+".dll" for name in (
    "K4os.Compression.LZ4","LiteEntitySystem","LiteNetLib","OpusSharp.Core","RefMagic","System.Runtime.CompilerServices.Unsafe","opus"))
def digest(blob):return hashlib.sha256(blob).hexdigest()
def verify(cond,detail):
    if not cond:raise RuntimeError(detail)
def dependencies():
    data=BASE.read_bytes()
    verify(digest(data)==BASE_HASH,"Coop3 archive differs from the reviewed baseline")
    with zipfile.ZipFile(io.BytesIO(data)) as old:
        names=old.namelist()
        verify(len(names)==len(set(names)) and COMMON<=set(names),"Incomplete or ambiguous baseline")
        payload={n:old.read(n) for n in COMMON}
        verify(digest(payload["BepInEx/plugins/CUCoreLib.dll"])=="e070e530f520597b9944175866c724a7d4c588dd76a112ab0d43926b0d9f3f3f","CUCoreLib ABI changed")
        return payload,digest(old.read(COOP))
def preflight():
    for name in (SINGLE,BOTH,HASHFILE):
        if (DIST/name).exists():raise FileExistsError(DIST/name)
    return dependencies()
def archive(files,expected):
    verify(set(files)==expected and len(files)==len({k.lower() for k in files}),"Unexpected package entry")
    out=io.BytesIO()
    with zipfile.ZipFile(out,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as dest:
        for name,data in sorted(files.items()):
            verify(data and not re.search(r"test|diag|\.log$|release-notes|\.pdb$|\.cfg$|\.cs$|\.ps1$|\.\.[\\/]",name,re.I),name)
            entry=zipfile.ZipInfo(name,(2026,12,15,0,0,0))
            entry.create_system=0
            dest.writestr(entry,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
    result=out.getvalue()
    with zipfile.ZipFile(io.BytesIO(result)) as check:
        verify(check.testzip() is None and sorted(check.namelist())==sorted(expected),"CRC or file list failed")
        for name,blob in files.items():verify(digest(check.read(name))==digest(blob),name)
    return result
def compose(runtime,products,help_text,notes):
    standalone={ABI:products[ABI],PLUGIN:products[PLUGIN],DOC:help_text}
    integrated={**runtime,**products,DOC:help_text,NOTES:notes}
    first=archive(standalone,{ABI,PLUGIN,DOC})
    second=archive(integrated,COMMON|{ABI,PLUGIN,COOP,PATCHER,DOC,NOTES})
    manifest=["# SHA-256 | CuSave / Contracts 1.0.0 | Coop 5.5.8-Coop4 | V1.0.2_MPv5.5.8-Coop4",
              "# Input only: "+BASE_HASH+"  "+BASE.name, digest(first)+"  "+SINGLE,digest(second)+"  "+BOTH,
              "# Shared DLL paths have identical payloads in both archives"]
    manifest.extend(digest(data)+"  "+name for name,data in sorted(integrated.items()) if name.lower().endswith(".dll"))
    return {SINGLE:first,BOTH:second,HASHFILE:("\n".join(manifest)+"\n").encode("utf-8")}
def run(*args):
    print("+", *args, flush=True)
    subprocess.run(list(args),cwd=ROOT,check=True)
def ps(script,*args):run("pwsh","-NoProfile","-NonInteractive","-File",str(ROOT/"scripts"/(script+".ps1")),*args)
def py(script,*args):run(sys.executable,"-B","-X","utf8",str(ROOT/"scripts"/script),*args)
def build_and_test():
    py("check_cusave.py","--fixtures")
    for c in ["ShipFullgame","PlaytestFullgame"]:
        ps("Build-ReviewRoslyn","-Configuration",c)
        folder=ROOT/("build/cusave-Coop4-"+c)
        verify((folder/"errors.log").read_text(encoding="utf-8-sig").strip()=="","Roslyn errors: "+c)
        verify((folder/"BuildInfo.cs").read_text(encoding="utf-8-sig").count("5.5.8-Coop4")==3,"Stale build version")
    ps("Build-AutoUpdatePatcher","-Configuration","ShipFullgame","-CuSaveOutput")
    for suite in ["SaveSlotStoreTests","UpdaterApplyTests"]:ps("Test-CuSave","-Name",suite)
    for suite in ["LoadReconnect","SteamLobbyRecovery","LesReload","GearOwner","LaboratoryControl","ChatLoadingBr","SurgeryUi"]:
        ps("Test-"+suite)
    py("check_test3_regressions.py")
    py("ChatLoadingBrTests/check_hooks.py",str(ROOT))
    py("ParadiseSkinTests/check_hooks.py",str(ROOT))
def publish():
    runtime,old=preflight()
    build_and_test()
    products={name:(OUT/Path(name).name).read_bytes() for name in [ABI,PLUGIN,COOP]}
    products[PATCHER]=(ROOT/"build/cusave-Coop4-patcher-ShipFullgame/TogetherAutoUpdaterPatcher.dll").read_bytes()
    verify(all(b[:2]==b"MZ" and len(b)>2048 for b in products.values()),"Invalid build product")
    verify(digest(products[COOP])!=old and "5.5.8-Coop4".encode("utf-16le") in products[COOP],"Old Coop assembly")
    verify("cuport.save".encode("utf-8") in products[PLUGIN],"Missing standalone plugin GUID")
    payload=compose(runtime,products,(ROOT/"docs"/DOC).read_bytes(),(ROOT/"docs"/NOTES).read_bytes())
    verify(digest(BASE.read_bytes())==BASE_HASH,"Baseline changed while testing")
    # Exclusive files. Roll back only files created in this invocation.
    created=[]
    try:
        for name,data in payload.items():
            dest=DIST/name
            with dest.open("xb") as stream:
                created.append(dest)
                stream.write(data);stream.flush();os.fsync(stream.fileno())
            verify(digest(dest.read_bytes())==digest(data),"Disk verification failed: "+name)
            print(dest, digest(data))
        verify(digest(BASE.read_bytes())==BASE_HASH,"Coop3 archive changed")
    except BaseException:
        for f in created:
            if f.parent==DIST and f.name in payload:f.unlink(missing_ok=True)
        raise
    print(payload[HASHFILE].decode("utf-8"))
if __name__=="__main__":
    if sys.argv[1:]!=["--release"]:raise SystemExit("Usage: python -B scripts/Release-CuSave.py --release")
    publish()
