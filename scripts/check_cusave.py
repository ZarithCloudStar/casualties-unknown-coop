"""Check split ownership, release metadata and read-only legacy fixtures."""
import gzip, json, re, sys
from pathlib import Path
from xml.etree import ElementTree as ET
root=Path(__file__).resolve().parents[1]
def text(f):return (root/f).read_text(encoding="utf-8-sig")
def coop(f):return text("ScavPrototypeMP/"+f)
def check(ok,name):
    if not ok:raise AssertionError(name)
    print("PASS",name)
def order(data,*needles):
    pos=0
    for needle in needles:pos=data.index(needle,pos)+len(needle)
    return True

def check_split():
    for project in ("CuSave.Contracts/CuSave.Contracts.csproj","CuSave/CuSave.csproj","ScavPrototypeMP/CasualtiesTogether.csproj"):
        ET.fromstring(text(project))
    props=ET.fromstring(text("Directory.Build.props"))
    check(all(props.findtext(".//"+k)=="5.5.8-Coop4" for k in ("ModVersion","NetworkVersion","UpdateReleaseVersion")) and
          '"_MPv" + BuildInfo.NETWORK_VERSION' in coop("ScavMultiplayer.cs"),"Coop4 runtime / handshake / update versions")
    abi=text("CuSave.Contracts/Contracts.cs")
    check(set(re.findall(r"^using (.*?);",abi,re.M))=={"System"} and
          not re.search(r"Reference |Harmony|Unity|ScavPlayer|NetBody|Newtonsoft|LiteEntitySystem",abi+text("CuSave.Contracts/CuSave.Contracts.csproj")),"pure contracts")
    shared="\n".join(text("CuSave/Shared/"+n+".cs") for n in (
        "SaveSlotStore","SavePolicy","SlotService","SlotScreen","SavePreview","SinglePlayer","MenuDialogUI","CoreSaveBridge"))
    plugin=text("CuSave/Plugin.cs")
    check(not re.search(r"\b(Together|Net|ScavPlayer|NetBody|LiteEntitySystem|Steamworks|WorldMP|PlayerCheckpoint|KSteam|UIBullshit|SaveSlotMode|SpSaveSlots)\b",shared+plugin)
        and "CasualtiesMP.dll" not in text("CuSave/CuSave.csproj"),"standalone dependency boundary")
    check("CuSave.csproj" not in coop("CasualtiesTogether.csproj") and "CuSave.Contracts.csproj" in coop("CasualtiesTogether.csproj")
        and "CuSave/Shared/*.cs" in coop("CasualtiesTogether.csproj"),"Coop contracts and embedded fallback only")
    check(order(plugin,"awaitingStart = !BindCoop()", "if (BindCoop()) return;", "HasConflictingHooks()", "harmony = new Harmony(Id)", "harmony.PatchAll(t)")
        and "host.TryAttach(" in plugin and 'BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)' in plugin,
        "legacy Coop rejection and soft startup ordering")
    check("Harmony.HasAnyPatches(\"cuport.save\")" in coop("Plugin.cs") and "CuSaveDispatch.Seal();" in coop("Plugin.cs") and
          "service != null" in shared and "version == Api" in shared and "caps & SaveCapabilities.Required" in shared,
          "one immutable provider with version and capabilities")
    check("UnpatchAll" not in shared+plugin and "harmony?.UnpatchSelf()" in plugin, "only own standalone patches removed")
    check("CoreSaveBridge.Install" in plugin and "CoreSaveBridge.Install" in coop("Plugin.cs")
        and "slot?.Writing == true ? slot.WritePath : slot?.LoadPrepared == true ? slot.ReadPath : null" in shared,
        "CUCoreLib 1.2 provider uses stage or prepared working data")
    save=coop("Patches/SavesystemPatch.cs")
    slots=coop("Compatibility/SaveSlots.cs")
    world=coop("Patches/WorldGenerationPatches.cs")
    check(all(plugin.count("[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem."+n+"))]")==1
          and save.count("[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem."+n+"))]")==1
          for n in ("SaveGame","TryLoadGame","HasSave")),"one owner per SaveSystem hook in each mode")
    check("CuSaveDispatch.Single.BeforeExit()" in slots and "CuSaveDispatch.Single.BeforeSaveGame()" in save and
          "CuSaveDispatch.Single.HasSave" in save and "CuSaveDispatch.Single.ReadPath" in save and
          "#if !FULLGAME\n[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.SaveAndExit))]" in world and
          not re.search(r"\bSpSaveSlots\b",world+save+slots),"unified SP / MP dispatch")
    check('if (!force && Net.IsRunning && Net.IsClient) return false;' in save and
          'return (Net.IsRunning || DedicatedServer.Active) && SaveSlots.HasSave' in save and
          'return mpsavefolder;\n        }\n        return CuSaveDispatch.Single.ReadPath;' in save,"MP slot isolation and client write guard")
    check(order(shared,"allowSerializer = true","SaveSystem.SaveGame();","var data = ValidateFile(path);","tx.Commit();")
        and order(shared,"Store.PrepareLoad(slot", "loading = slot", "menu.LoadRun();") and "code.opcode = OpCodes.Pop" in plugin,
        "SP stage, validate, vote and load from copy")
    check(order(slots,"store.Publish(request","writeDirectory = stage","writeAndValidate();","Validate(stage);","tx.Commit();","CommitSerial++")
        and "File.Replace(temp, file, backup, true)" in shared and "stream.Flush(true)" in shared, "publish after validation, flush and atomic head")
    check(order(slots,'CharacterReadyGate.Allow("LoadRun")',"WaitForPreviousWorldDisconnects()", "StartPreparedSlot(slot);")
        and order(slots,"PrepareLoadSlot(slot);","PreRunScript.instance.LoadRun();") and "LoadReconnect.Begin(guests)" in slots
        and "LoadReconnect.FailHost()" in slots,"load gate and reconnect recovery")
    runtime=coop("SyncSystems/WorldMP.cs")
    check(order(runtime,"public static void LoadVanillaGeneratedWorld","SaveSlots.WaitForPreviousWorldDisconnects()",
        "CharacterReadyGate.Allow(", "SaveSlots.ApplyPreparedSettings()", "LoadReconnect.WorldLoadingStarted(world)"),
        "Coop keeps world load sequencing")
    handoff=coop("HostTransfer/LobbyHostTransfer.cs")
    check(order(handoff,"rollbackSave = SaveSlots.ImportTransferredSlot", "SetLobbyData(room, CompleteLobbyKey", "rollbackSave = rollbackAuthority = null")
        and "rollbackSave?.Invoke()" in handoff and "ReadCore(slot)?.generation != generation" in shared, "handoff rollback guarded by generation")
    dedicated=coop("Net/DedicatedServer.cs")
    check('Path.Combine(DedicatedServer.Root, _mpsavefolder_name)' in save and '"profile-" + profile.ToLowerInvariant()' in dedicated and
          "SaveSlots.PrepareDedicatedLoad(SaveSlot)" in dedicated and "SaveKind.DedicatedStop" in dedicated and
          "SaveRole.Dedicated" in shared, "dedicated profile, load and shutdown routes")
    check("SaveSlotStore.Count" in shared and "const int Count = 5" in shared and
          "head.meta.schema != 1" in shared and 'schema = 1' in abi and "CopySoloLegacy" in shared and
          "MigrateLocked" in shared and 'File.Copy(path, Path.Combine(stage, "save.sv"))' in shared, "schema 1 and copy-only imports")
    check('document.magic != "CTWO"' in coop("Compatibility/WorldObjectSnapshotData.cs")
        and "WorldObjectSnapshotData.Validate" in slots and "WorldSnapshotTransfer.Inflate" in slots
        and "PlayerCheckpoint.WriteOne" in slots and "DeferredPlayerSaveRestore.InProgress" in slots,
        "Coop retains CTWO, player checkpoint and restore guards")

def read_body(folder):
    data=json.loads(gzip.decompress((folder/"save.sv").read_bytes()))
    if not all(k in data for k in ("biome","body","items")):raise ValueError("incomplete save")
    return data
def snapshot(folder):
    rules=json.loads((folder/"mp_rules.json").read_text(encoding="utf-8-sig"))
    data=read_body(folder)
    if not rules["LEVEL"]:raise ValueError("not a level snapshot")
    doc=json.loads(gzip.decompress((folder/"world_objects.bin").read_bytes()))
    if doc["magic"]!="CTWO" or doc["version"] not in (1,2,3) or doc["structureCatalog"] not in (0,1):
        raise ValueError("unknown CTWO")
    if data["biome"]!=doc["biome"] or rules["SAVEID"]!=data["cId"] or doc["saveId"]!=data["cId"]:
        raise ValueError("fixture identity differs")
    sizes=[len(gzip.decompress((folder/f).read_bytes())) for f in ("world_tiles.bin","world_fluid.bin")]
    if sizes!=[doc["width"]*doc["height"]]*2:raise ValueError("terrain mismatch")
    for sub in folder.glob("NAME_*"):read_body(sub)
    return doc
def check_fixtures():
    fixtures=root/"build/ui-fix-regression"
    heads=list(fixtures.glob("build/evidence/codex-ui-fix4/*/sp-*/slots/slot1/current.json"))
    check(len(heads)>=4,"SP samples available")
    for index in heads:
        v=json.loads(index.read_text("utf-8-sig"))
        if not re.fullmatch("[0-9a-f]{32}",v["generation"]):raise ValueError("bad generation")
        meta=v["meta"]; body=read_body(index.parent/v["generation"])
        check(meta["schema"]==1 and meta["mode"]=="sp" and meta["layer"]==body["biome"] and
              body["character"] in range(3) and body["runTime"]>=0,"SP preview "+str(index.relative_to(fixtures)))
    for name in ("three-release","three-new-final","three-verified"):
        folder=fixtures/name/"build/evidence/codex-three-new/drop/save"
        if name=="three-verified":
            try:snapshot(folder)
            except FileNotFoundError as missing:
                check(Path(missing.filename).name=="world_objects.bin","incomplete LEVEL fixture rejected")
            else:raise AssertionError("unexpected complete fixture")
        else:
            doc=snapshot(folder)
            check(bool(doc["objects"]) and bool(doc["backgrounds"]),"CTWO "+name+" objects="+str(len(doc["objects"]))+
                  " backgrounds="+str(len(doc["backgrounds"])))
if __name__=="__main__":
    check_split()
    if "--fixtures" in sys.argv:check_fixtures()
