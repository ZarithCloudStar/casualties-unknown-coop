using System;
using System.IO;
using System.Collections.Generic;
using Mode = Together.SlotPicker.Mode;
using System.Reflection;
using System.Linq;
using Together;
using Newtonsoft.Json.Linq;
using static System.IO.Path;
using static Together.SaveSlotStore;

static class Program {
    static void Test(bool ok, string name) {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static string Digest(string dir, string exclude = null) => string.Join(";", Directory.GetFiles(dir,"*",SearchOption.AllDirectories)
        .Where(x => exclude == null || !x.StartsWith(exclude + DirectorySeparatorChar))
        .OrderBy(x=>x).Select(f => GetRelativePath(dir,f)+Hash(f)));
    static void PreviewRows(SaveSlotStore source, string profile) {
        var store = new SaveSlotStore(profile);
        for (int i = 1; i <= 12; i++) {
            string side = Combine(store.Root, $"coop4-{i}.coop");
            Directory.CreateDirectory(side);
            Json(Combine(side, "manifest.json"), new SlotHead {
                slot=i, destination=$"coop4-{i}.sv", meta=new SlotMeta { name=$"存档 {i}", savedAtUnix=i, modVersion="test" }
            });
            if (i == 2) File.WriteAllText(Combine(side, "save.sv"), "broken gzip");
            else if (i != 3) File.Copy(Combine(source.Data(1), "save.sv"), Combine(side, "save.sv"));
            if (i != 3) File.Copy(Combine(source.Data(2), "host_save.sv"), Combine(side, "host_save.sv"));
        }
        string before = Digest(profile);
        var heads = store.MenuHeads().OrderBy(h => h.slot).ToArray();
        bool Matches(SlotPreview row, int slot) {
            var j = SaveSlotStore.Check(Combine(source.Data(slot), "save.sv"));
            return row != null && row.Character == (int)j["character"] && row.CharacterId == (int)j["cId"] &&
                row.Biome == (int)j["biome"] && row.Distance == (int)j["totalTraveled"] &&
                row.Duration == TimeSpan.FromSeconds((float)j["runTime"]).ToString(@"hh\:mm\:ss") &&
                row.Cheated == (bool)j["cheatedSave"];
        }
        Test(heads.Length==12 && Matches(heads[0].preview,1) && Matches(heads[1].preview,2),
            "all six preview fields from primary, then backup on invalid gzip");
        Test(heads[2].preview==null && Matches(heads[3].preview,1) && store.Heads.All(h=>h.preview==null),
            "unreadable preview isolated and absent from normal slot scans");
        Test(before==Digest(profile) && !Directory.GetFiles(store.Root,"*.sv").Any() &&
            JObject.FromObject(heads[0])["preview"]==null, "preview leaves files, anchors and manifest schema untouched");
        foreach (int count in new[] { 0, 5, 6, 12 }) {
            var load = new SlotPicker(Mode.Load, heads.Take(count));
            var save = new SlotPicker(Mode.Save, heads.Take(count));
            Test(load.RowCount==count && save.RowCount==count+1 && save.RowAt(0)==null &&
                Enumerable.Range(0,count).All(i => load.RowAt(i)==heads[count-1-i] && save.RowAt(i+1)==load.RowAt(i)),
                $"dynamic rows, newest first, extra new row only when writing ({count})");
            if (count <= 5) continue;
            const float viewport = 720;
            float scrollToEnd = load.ContentHeight - viewport;
            float lastBottom = -SlotPicker.RowY(count-1) + SlotPicker.RowHeight/2;
            Test(SlotPicker.RowY(0)==-69 && load.ContentHeight==count*138 && scrollToEnd>0 &&
                lastBottom-scrollToEnd==viewport, $"scroll extent reaches last row ({count})");
        }
    }
    // Invoke the shipped menu entry points and confirmation without drawing a
    // Unity frame. Inject the isolated store before any SaveSlots access.
    static void MenuCallbacks(Assembly assembly, string profile) {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var menu = assembly.GetType("Together.SaveSlotMenu",true);
        var storeType = assembly.GetType("Together.SaveSlotStore",true);
        void UseProfile(string path) {
            var isolated = storeType.GetConstructor(BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(string)},null)
                .Invoke(new object[]{path});
            assembly.GetType("Together.SaveSlots",true).GetField("store",flags).SetValue(null,isolated);
        }
        UseProfile(profile);
        void Call(string method, params object[] values) => menu.GetMethod(method,flags).Invoke(null,values);
        bool Open() => (bool)menu.GetProperty("IsOpen",flags).GetValue(null);
        int calls = 0, selected = 0;
        Action<int,string> callback = (slot, name) => {
            if (Open() || string.IsNullOrEmpty(name)) throw new Exception("menu still open or missing name");
            calls++;
            selected = slot;
        };
        Call("Open",true,callback);
        Call("ClosePicker");
        Test(calls==0 && !Open(),"cancel does not invoke callback");
        Call("Open",true,callback);
        object picker = menu.GetField("picker",flags).GetValue(null);
        var rows = (Array)picker.GetType().GetField("Rows",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(picker);
        var last = rows.GetValue(rows.Length-1);
        Call("SelectRow",last);
        Test(calls==0 && Open(),"shipped row selection previews without loading");
        Call("Submit");
        Test(calls==1 && selected==(int)last.GetType().GetField("slot").GetValue(last),"shipped footer loads selected row");
        Call("Open",false,callback);
        Call("Submit");
        Test(calls==2 && selected==3,"shipped save callback");
        Call("OpenTransferSource",callback);
        Call("Submit");
        Test(calls==3 && selected is 1 or 2,"shipped transfer source callback");
        Call("OpenTransferReceive",callback);
        Call("Submit");
        Test(calls==4 && selected==3,"shipped transfer receive callback");
        Test(!(bool)menu.GetField("legacyCheckRequested",flags).GetValue(null),"no legacy prompt requested by startup or picker");
        string deferred = profile + "-defer";
        Copy(Combine(profile,"sp_save"),Combine(deferred,"sp_save"));
        UseProfile(deferred);
        string before = Digest(deferred);
        Call("OnMultiplayerMenuOpened");
        Test((bool)menu.GetField("legacyCheckRequested",flags).GetValue(null),"multiplayer menu requests legacy check");
        Call("CheckLegacy");
        Test(Open(),"first multiplayer check opens legacy prompt");
        Call("DeferMigration");
        Call("OnMultiplayerMenuOpened");
        Test(!Open() && !(bool)menu.GetField("legacyCheckRequested",flags).GetValue(null) && Digest(deferred)==before &&
            new LegacyMigration(new SaveSlotStore(deferred),_=>{}).Needed, "defer is process-only and never marks legacy files skipped");
    }
    static void CandidateFailures(string profile, string sample, Action<string> validate) {
        var store = new SaveSlotStore(profile);
        var migration = new LegacyMigration(store,validate);
        string marker = Combine(store.State,"migration.json"), pending = Combine(store.State,"pending");
        string sp = Combine(profile,"sp_save"), mp = Combine(profile,"mp_save","slots");
        string valid = Combine(sample,"save.sv");
        void Bad(string dir, bool missing) {
            Directory.CreateDirectory(dir);
            var data = Check(valid);
            if (missing) data.Remove("character"); else data["character"] = "invalid";
            using var stream = File.Create(Combine(dir,"save.sv"));
            using var gzip = new System.IO.Compression.GZipStream(stream,System.IO.Compression.CompressionMode.Compress);
            using var writer = new StreamWriter(gzip);
            writer.Write(data.ToString());
        }
        Bad(sp,false);
        var first = Combine(sp,"slots","slot1","current");
        Bad(first,true);
        string index = Combine(sp,"slots","slot2");
        Directory.CreateDirectory(index);
        File.WriteAllText(Combine(index,"current.json"),"{");
        string corrupt = Combine(mp,"slot1","current");
        Copy(sample,corrupt,true);
        Bad(Combine(corrupt,"NAME_bad"),false);
        string Old() => Digest(sp)+Digest(mp);
        string old = Old();
        for (int i=0;i<2;i++) {
            bool rejected=false;
            try { migration.Run(); } catch (InvalidDataException) { rejected=true; }
            string report = File.ReadAllText(migration.Report);
            Test(rejected && migration.Needed && !File.Exists(marker) && !Directory.Exists(pending) &&
                !Directory.GetFiles(profile,"*.sv").Any() && !Directory.EnumerateFileSystemEntries(store.Root).Any() &&
                old==Old() && report.Contains(Combine(first,"save.sv")) && report.Contains("character 缺失") &&
                report.Contains(Combine(sp,"save.sv")) && report.Contains("character 类型错误") && report.Contains("String") &&
                report.Contains(Combine(index,"current.json")) && report.Contains(Combine(corrupt,"NAME_bad","save.sv")) &&
                !report.Contains(pending), "all corrupt candidates retained and reported, retry " + i);
        }
        string good = Combine(sp,"slots","slot3","current");
        Directory.CreateDirectory(good);
        File.Copy(valid,Combine(good,"save.sv"));
        var readOnly = new FileInfo(Combine(good,"save.sv")) { IsReadOnly=true };
        Copy(sample,Combine(mp,"slot2","current"),true);
        old = Old();
        bool aborted = false;
        try { new LegacyMigration(store, _=>throw new IOException("disk")).Run(); }
        catch (IOException e) { aborted=e.Message=="disk"; }
        Test(aborted && !Directory.Exists(pending) && !File.Exists(marker) && old==Old() &&
            !Directory.GetFiles(profile,"*.sv").Any() && !store.Heads.Any(),"infrastructure failure aborts mixed batch");
        try { migration.Run(n=>{ if (n==2) throw new IOException("interrupt"); }); }
        catch (IOException e) when (e.Message=="interrupt") { }
        Test(!File.Exists(marker) && !Directory.Exists(pending) && old==Old() &&
            !Directory.GetFiles(profile,"*.sv").Any() && !Directory.EnumerateFileSystemEntries(store.Root).Any(),
            "mixed publication rollback clears plan and both roots");
        bool conflict = false;
        try { migration.Run(n=>{ if (n==1) File.WriteAllText(marker,"foreign"); }); }
        catch (IOException) { conflict=true; }
        Test(conflict && File.ReadAllText(marker)=="foreign" && !Directory.Exists(pending) && old==Old() &&
            !Directory.GetFiles(profile,"*.sv").Any() && !Directory.EnumerateFileSystemEntries(store.Root).Any(),
            "marker conflict preserves foreign marker and rolls back our publication");
        File.Delete(marker);
        migration.Run();
        var result = JObject.Parse(File.ReadAllText(marker));
        Test(result["records"].Count()==2 && result.Value<int>("skipped")==4 &&
            (string)result["records"][0]["source"]==good && (string)result["records"][1]["source"]==Combine(mp,"slot2","current") &&
            Hash(Directory.GetFiles(profile,"*.sv").Single())==Hash(valid) && store.Ids.SequenceEqual(new[]{2}) &&
            Directory.GetFileSystemEntries(store.Root).Length==2 && old==Old() && !Directory.Exists(pending) &&
            File.ReadAllText((string)result["report"]).Contains("character 缺失"), "only valid solo and MP published and marked");
        readOnly.Refresh();
        Test(readOnly.IsReadOnly && !new FileInfo(Directory.GetFiles(profile,"*.sv").Single()).IsReadOnly,
            "read-only source retained, published copy writable");
        string before = Digest(profile);
        migration.Run();
        Test(!migration.Needed && before==Digest(profile),"partial success never reimports skipped saves");
        Directory.CreateDirectory(pending);
        Json(Combine(pending,"plan.json"),new { });
        new SaveSlotStore(profile);
        Test(!Directory.Exists(pending) && before==Digest(profile),"restart after marker cleans spent plan without rollback");
    }
    static void TestRecovery(string root, string sample, Action<string> validate) {
        for (int step = 0; step <= 6; step++) {
            string profile = Combine(root, "crash" + step);
            var store = new SaveSlotStore(profile);
            store.Publish(1, new SlotMeta { name="old" }, sample, validate);
            string previous = store.Read(1).destination;
            string old = store.Data(1);
            store.Publish(1, new SlotMeta { name="new" }, sample, validate);
            string side = store.Data(1), anchor = ChangeExtension(side, ".sv");
            string id = GetFileNameWithoutExtension(side);
            string stage = Combine(store.State, id);
            string archived = stage + ".previous";
            string digest = (string)typeof(SaveSlotStore).GetMethod("Digest",BindingFlags.NonPublic|BindingFlags.Static)
                .Invoke(null,new object[] {side,false});
            // Reconstruct each durable boundary using a pair of real sealed generations.
            Json(Combine(store.State, "publication.json"), new { id, previous, digest, slot = 1 });
            if (step < 4 || step == 6) File.Move(anchor, stage + ".tmp");
            if (step < 3 || step == 6) Directory.Move(side, stage);
            if (step == 6) File.Delete(Combine(store.State,"publication.json")); // older build
            if (step < 2) Directory.Move(archived, old);
            if (step < 1) File.Move(archived + ".sv", Combine(store.Root, previous));
            if (step == 5) File.WriteAllText(Combine(side, "mp_rules.json"), "broken");
            store = new SaveSlotStore(profile);
            store.PrepareLoad(1, validate);
            Test(store.Ids.Length == 1 && store.Read(1).meta.name == (step == 3 || step == 4 ? "new" : "old")
                && Hash(ChangeExtension(store.Data(1), ".sv")) == Hash(Combine(store.Working,"save.sv")),
                "publication restart boundary " + step);
            var marker = Combine(store.Working,"sentinel");
            File.WriteAllText(marker,"old");
            int calls = 0;
            try { store.PrepareLoad(1, _ => { if (++calls == 2) throw new IOException("injected"); }); }
            catch (IOException) { }
            Test(calls == 2 && File.Exists(marker), "failed working copy preserves previous session");
            Directory.Move(store.Working, Combine(store.State,"session.previous"));
            store = new SaveSlotStore(profile);
            Test(File.Exists(marker), "interrupted working switch recovers");
        }
        var dest = Combine(root,"body","NAME_test");
        var bytes = File.ReadAllBytes(Combine(sample,"save.sv"));
        void Reject(string path) => throw new IOException("injected validation failure");
        try { AtomicCheckpoint.Write(dest, bytes, Reject); } catch (IOException) { }
        Test(!Directory.Exists(dest), "failed first checkpoint leaves no player directory");
        AtomicCheckpoint.Write(dest, bytes, path => Check(path));
        string target = Combine(dest,"save.sv");
        string original = Hash(target);
        try { AtomicCheckpoint.Write(dest, new byte[]{1}, Reject); } catch (IOException) { }
        Test(Hash(target) == original, "failed validation preserves old player bytes");
        if (OperatingSystem.IsWindows()) {
            bool failed = false;
            using (File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None)) {
                try { AtomicCheckpoint.Write(dest,new byte[]{2},_=>{}); } catch (IOException) { failed=true; }
            }
            Test(failed && Hash(target)==original, "locked destination preserves old player bytes");
        }
        AtomicCheckpoint.Write(dest, bytes, path => Check(path));
        Test(Hash(target)==original, "validated replacement succeeds after unlock");
        var empty = new SaveSlotStore(Combine(root,"empty-player"));
        Copy(sample,empty.Working,true);
        Directory.CreateDirectory(Combine(empty.Working,"NAME_empty"));
        empty.Publish(1,new SlotMeta{name="clean"},empty.Working,validate);
        Test(!Directory.Exists(Combine(empty.Data(1),"NAME_empty")), "empty legacy directory cannot block publication");
        File.WriteAllText(Combine(empty.Working,"NAME_empty","save.sv"),"corrupt");
        bool invalid = false;
        try { empty.Publish(1,new SlotMeta{name="bad"},empty.Working,validate); } catch (Exception) { invalid = true; }
        Test(invalid && empty.Read(1).meta.name=="clean","damaged player is retained and reported");
    }

    static void Main(string[] args) {
        var root = Combine(args[0],"profile");
        var store = new SaveSlotStore(root);
        var plugin = args[1];
        var game = args[4];
        AppDomain.CurrentDomain.AssemblyResolve += (_, request) => {
            string name = new AssemblyName(request.Name).Name + ".dll";
            foreach (string dir in new[] { game + @"\CasualtiesUnknown_Data\Managed",game + @"\BepInEx\core","libs/dlls","libs/dlls/CUCoreLib" }) {
                string file = Combine(dir,name);
                if (File.Exists(file)) return Assembly.LoadFrom(GetFullPath(file));
            }
            return null;
        };
        var assembly = Assembly.LoadFrom(plugin);
        Test(!assembly.GetReferencedAssemblies().Any(a=>a.Name.StartsWith("CuSave")), "no CuSave dependency");
        var validate = assembly.GetType("Together.SaveSlots",true).GetMethod("ValidateCore", BindingFlags.NonPublic|BindingFlags.Static);
        void Validate(string dir) => validate.Invoke(null,new object[]{dir,(Action<string>)Console.WriteLine});
        TestRecovery(Combine(args[0],"recovery"),args[2],Validate);
        if (args.Length > 5 && !string.IsNullOrEmpty(args[5])) {
            var fixture = new SaveSlotStore(Combine(args[0],"feedback-slot"));
            string name = GetFileName(args[5]);
            Copy(args[5],Combine(fixture.Root,name));
            fixture.PrepareLoad(7,Validate);
            var head = fixture.Read(7);
            Test(head.destination == ChangeExtension(name,".sv") && head.players.Length == 2 &&
                head.players.All(p => Hash(Combine(fixture.Working,p,"save.sv")) == Hash(Combine(args[5],p,"save.sv"))),
                "slot 7 " + name + " world validated and both characters copied intact");
        }
        CandidateFailures(Combine(args[0],"candidate-failures"),args[2],Validate);
        var migration = new LegacyMigration(store,Validate);
        Test(!migration.Needed && store.Root == Combine(root,"mp_save","coop4") && store.LegacyRoot == root &&
            store.State == Combine(root,".coop4"), "empty profile and independent roots");
        Test(assembly.GetType("Together.SaveSlotStore",true).GetMethod("Export",BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) == null,
            "no export API in ShipFullgame");
        Test(!new SlotPicker(Mode.Load, store.Heads).CanSubmit && !new SlotPicker(Mode.Send, store.Heads).CanSubmit, "empty load/send disabled");
        string mp = Combine(root,"mp_save"), sp = Combine(root,"sp_save");
        Directory.CreateDirectory(sp);
        File.Copy(Combine(args[2],"save.sv"),Combine(sp,"save.sv"));
        File.WriteAllText(Combine(root,"existing.sv"),"untouched");
        string single = Combine(sp,"slots","slot2","old");
        Directory.CreateDirectory(single);
        File.Copy(Combine(args[3],"save.sv"),Combine(single,"save.sv"));
        for (int i=1;i<=2;i++) {
            string slot = Combine(mp,"slots","slot"+i), current = Combine(slot,"current");
            Copy(args[i+1],current,true);
            var rules = JObject.Parse(File.ReadAllText(Combine(current,"mp_rules.json")));
            Test(rules.Value<string>("GAMEVERSION")=="1.0.2" && rules.Value<string>("MPVERSION").StartsWith(i==1?"5.5.8":"5.5.6"), "sample "+rules["MPVERSION"]);
            Json(Combine(slot,"current.json"),new { generation="current", meta=new { name="旅程 "+i, hostName="测试主机", playerCount=2 } });
            Directory.CreateDirectory(Combine(slot,"stale"));
            File.WriteAllText(Combine(slot,"stale","save.sv"),"bad");
        }
        Copy(args[2],Combine(mp,"_session"),true);
        var playerDir = Directory.GetDirectories(Combine(mp,"_session")).First(Player);
        Copy(playerDir,Combine(mp,"slots","slot1","current","STEAM_76561198000000001"));
        using (var blocked = new FileStream(Combine(sp,"save.sv"),FileMode.Open,FileAccess.Read,FileShare.None)) {
            bool refused = false;
            try { migration.Run(); } catch (IOException) { refused=true; }
            Test(refused && Directory.GetFiles(root,"*.sv").Length==1 && !store.Heads.Any(),"backup read failure prevents publication");
        }
        string before = Digest(mp,store.Root)+Digest(sp);
        bool injected=false;
        try { migration.Run(n=>{if (n==6) { injected=true; throw new IOException(); }}); }
        catch (IOException) {}
        Test(injected && !Directory.EnumerateFileSystemEntries(store.Root).Any() && Directory.GetFiles(root,"*.sv").Length==1 &&
            !File.Exists(Combine(store.State,"migration.json")),"rollback after all six moves across both roots");
        migration.Run();
        var backup = JObject.Parse(File.ReadAllText(Combine(store.State,"migration.json"))).Value<string>("backup");
        Test(before == Digest(Combine(backup,"mp_save"))+Digest(Combine(backup,"sp_save")), "backup hash match");
        var solo = Directory.GetFiles(root,"solo-*.sv");
        var anchors = solo.Concat(Directory.GetFiles(store.Root,"coop4-*.sv")).ToArray();
        Test(solo.Length==2 && anchors.Length==4 && store.Ids.Length==2 && Directory.GetFiles(root,"*.sv").Length==3
            && !Directory.GetFiles(root,"coop4-*.sv").Any(), "official scan sees 2 solo + original only, 2 MP isolated");
        Test(store.Read(1).meta.hostName=="测试主机" && store.Read(1).meta.playerCount==2 &&
            store.Read(1).meta.modVersion.StartsWith("5.5.8"), "migrated details retained");
        var published = Digest(store.Root) + Digest(store.State);
        migration.Run();
        Test(!migration.Needed && published==Digest(store.Root)+Digest(store.State) && Directory.GetFiles(root,"*.sv").Length==3,"idempotent");
        var unzip = Assembly.LoadFrom(Combine(game,@"CasualtiesUnknown_Data\Managed\Assembly-CSharp.dll")).GetType("SaveSystem").GetMethod("Unzip");
        foreach (string path in anchors)
            JObject.Parse((string)unzip.Invoke(null,new object[]{File.ReadAllBytes(path)}));
        Test(true,"1.1 SaveSystem.Unzip + JObject");
        foreach (int i in store.Ids) {
            var h = store.Read(i);
            var path = Combine(store.Root,h.destination);
            var hash = Hash(path);
            store.PrepareLoad(i,Validate);
            store.PrepareLoad(i,Validate);
            Test(Hash(path)==hash,"reusable MP "+i);
            File.Delete(path);
            store.Restore(i);
            Test(Hash(path)==hash,"restore "+i);
        }
        Test(before==Digest(mp,store.Root)+Digest(sp) && File.ReadAllText(Combine(root,"existing.sv"))=="untouched","sources and official root unchanged");
        Test(!Directory.GetFiles(root,"coop4-player-*.sv",SearchOption.AllDirectories).Any(),"no new player files");
        foreach (var page in new[] { Mode.Load, Mode.Send, Mode.Save, Mode.Receive }) {
            var picker = new SlotPicker(page,store.Heads);
            if (picker.Writing) {
                Test(picker.Selected==null && picker.Submit(store,out int next,out _) && next==3, page+" new slot");
            }
            picker.Select(store.Read(2));
            if (picker.Writing) {
                Test(!picker.Submit(store,out _,out _) && picker.Confirming, page+" first click cannot overwrite");
                picker.Select(store.Read(1));
                Test(!picker.Confirming, page+" selection resets confirmation");
                picker.Select(store.Read(2));
                if (page==Mode.Save) picker.Edit("新名称");
                picker.Submit(store,out _,out _);
            }
            Test(picker.Submit(store,out int selected,out string name) && selected==2 &&
                name==(page==Mode.Save?"新名称":"旅程 2"),page+" confirmed slot and name");
        }

        PreviewRows(store,Combine(args[0],"previews"));
        MenuCallbacks(assembly,root);

        // Old Coop4 mixed solo and MP anchors. Simulate a completed import,
        // a consumed anchor, a loose file and a resident slot with the same ID.
        string old = Combine(args[0],"upgrade");
        var existing = new SaveSlotStore(old);
        var resident = store.Read(1);
        Copy(store.Data(1),Combine(existing.Root,ChangeExtension(resident.destination,".coop")));
        File.Copy(Combine(store.Root,resident.destination),Combine(existing.Root,resident.destination));
        string residentHash = Digest(existing.Data(1));
        foreach (var h in store.Heads) {
            Copy(store.Data(h.slot),Combine(old,ChangeExtension(h.destination,".coop")));
            if (h.slot==1) File.Copy(Combine(store.Root,h.destination),Combine(old,h.destination));
        }
        var soloName = "coop4-"+Guid.NewGuid().ToString("N")+".sv";
        File.Copy(solo[0],Combine(old,soloName));
        Copy(sp,Combine(old,"sp_save"));
        File.WriteAllText(Combine(old,"official.sv"),"solo");
        var marker = Combine(existing.State,"migration.json");
        Json(marker,new {records=new[]{new {player="solo",destination=soloName}}});
        string markerHash = Hash(marker);
        File.WriteAllText(Combine(existing.State,"backup-sentinel"),"old backup");
        string export = "coop4-player-123.sv";
        File.WriteAllText(Combine(old,export),"old player");
        File.WriteAllText(Combine(old,"coop4-loose.sv"),"loose");
        var upgrade = new SaveSlotStore(old);
        Test(upgrade.Ids.SequenceEqual(new[]{1,2,3}) && Digest(upgrade.Data(1))==residentHash &&
            upgrade.Read(1).destination==resident.destination && upgrade.Read(2).destination!=resident.destination,
            "root sidecars moved, filename and slot collisions preserve resident");
        Test(!Directory.GetDirectories(old,"*.coop").Any() && Directory.GetFiles(old,"*.sv").Length==2 &&
            Hash(Combine(old,soloName))==Hash(solo[0]) && File.ReadAllText(Combine(old,"official.sv"))=="solo" &&
            File.ReadAllText(Combine(upgrade.Root,"legacy-exports",export))=="old player" &&
            File.ReadAllText(Combine(upgrade.Root,"coop4-loose.sv"))=="loose", "old solo exempt and old exports retained outside vanilla scan");
        Test(!new LegacyMigration(upgrade,Validate).Needed && Hash(marker)==markerHash &&
            File.ReadAllText(Combine(upgrade.State,"backup-sentinel"))=="old backup","previous migration and backup retained");
        foreach (int id in upgrade.Ids) upgrade.PrepareLoad(id,Validate);
        string upgraded = Digest(old);
        Test(new SaveSlotStore(old).Ids.Length==3 && Digest(old)==upgraded,"restart after relocation does not duplicate slots");
        // Resume after the colliding side directory moved, before rebinding its manifest or moving the anchor.
        var resume = new SaveSlotStore(Combine(args[0],"relocate"));
        string target = "coop4-"+Guid.NewGuid().ToString("N")+".coop";
        Copy(store.Data(1),Combine(resume.Root,target));
        string manifest = Combine(resume.Root,target,"manifest.json");
        var original = JObject.Parse(File.ReadAllText(manifest));
        original["meta"]["modVersion"] = null;
        File.WriteAllText(manifest,original.ToString());
        File.Copy(Combine(store.Root,resident.destination), Combine(resume.LegacyRoot,resident.destination));
        Json(Combine(resume.State,"relocate.json"),new {name=ChangeExtension(resident.destination,".coop"),target,slot=7});
        resume = new SaveSlotStore(resume.LegacyRoot);
        Test(resume.Read(7).destination==ChangeExtension(target,".sv") && File.Exists(Combine(resume.Root,resume.Read(7).destination)) &&
            !File.Exists(Combine(resume.State,"relocate.json")) && !Directory.GetFiles(resume.LegacyRoot,"*.sv").Any(),
            "interrupted root relocation resumes with matching pair");
        Test(resume.MenuHeads().Single().meta.modVersion.StartsWith("5.5.8") && resume.Read(7).meta.modVersion==null,
            "early Coop4 version shown without rewriting metadata");
        // Both roots may be populated before the user accepts legacy migration.
        var coexist = new SaveSlotStore(Combine(args[0],"coexist"));
        Copy(store.Data(1),Combine(coexist.Root,ChangeExtension(resident.destination,".coop")));
        Copy(args[2],Combine(coexist.LegacyRoot,"mp_save"),true);
        new LegacyMigration(coexist,Validate).Run();
        string backupDir = Directory.GetDirectories(coexist.State,"backup-*").Single();
        Test(coexist.Ids.SequenceEqual(new[]{1,2}) && Digest(coexist.Data(1))==residentHash &&
            !Directory.Exists(Combine(backupDir,"mp_save","coop4")), "legacy backup excludes resident MP subtree and import avoids taken slot");

        // Recreate the durable state left by termination between root moves.
        var interrupted = new SaveSlotStore(Combine(args[0],"interrupted"));
        var staged = Combine(interrupted.State,"pending");
        Directory.CreateDirectory(staged);
        var moved = "coop4-" + Guid.NewGuid().ToString("N") + ".sv";
        var dest = Combine(interrupted.LegacyRoot,moved);
        File.Copy(anchors[0],dest);
        Json(Combine(staged,"plan.json"),new Dictionary<string,string>{{moved,Hash(dest)}});
        Copy(sp,Combine(interrupted.LegacyRoot,"sp_save"));
        interrupted = new SaveSlotStore(interrupted.LegacyRoot);
        new LegacyMigration(interrupted,Validate).Run();
        Test(!File.Exists(dest) && !File.Exists(Combine(interrupted.Root,moved)) && Directory.GetFiles(interrupted.LegacyRoot,"*.sv").Length==2,
            "pre-upgrade interrupted plan recovered before relocation");
        var split = new SaveSlotStore(Combine(args[0],"split"));
        staged = Combine(split.State,"pending");
        Directory.CreateDirectory(staged);
        string mpFile = Combine(split.Root,moved);
        string spFile = Combine(split.LegacyRoot,GetFileName(solo[0]));
        File.Copy(anchors[0],mpFile);
        File.Copy(solo[0],spFile);
        Json(Combine(staged,"plan.json"),new Dictionary<string,string>{{"sp/"+GetFileName(spFile),Hash(spFile)},{"mp/"+moved,Hash(mpFile)}});
        File.AppendAllText(mpFile,"changed");
        bool guarded = false;
        try { new SaveSlotStore(split.LegacyRoot); } catch (IOException) { guarded = true; }
        Test(guarded && File.Exists(mpFile) && Directory.Exists(staged), "interrupted recovery preserves externally changed targets");
        File.Copy(anchors[0],mpFile,true);
        split = new SaveSlotStore(split.LegacyRoot);
        Test(!File.Exists(spFile) && !File.Exists(mpFile) && !Directory.Exists(staged),"two-root interrupted commit recovery");
        var session = new SaveSlotStore(Combine(args[0],"session"));
        Copy(args[2],Combine(session.LegacyRoot,"mp_save","_session"),true);
        new LegacyMigration(session,Validate).Run();
        Test(session.Ids.Length==1,"session-only recovery");
        var broken = new SaveSlotStore(Combine(args[0],"broken"));
        var src = Combine(broken.LegacyRoot,"sp_save");
        Directory.CreateDirectory(src);
        File.WriteAllText(Combine(src,"save.sv"),"invalid");
        bool rejected = false;
        try { new LegacyMigration(broken,Validate).Run(); } catch(InvalidDataException) { rejected=true; }
        Test(rejected && !Directory.GetFiles(broken.LegacyRoot,"*.sv").Any(),"bad gzip rejected");
        var flat = new SaveSlotStore(Combine(args[0],"flat"));
        Copy(args[2],Combine(flat.LegacyRoot,"mp_save"),true);
        new LegacyMigration(flat,Validate).Run();
        Test(flat.Ids.Length==1,"flat mp");
        flat.PrepareLoad(1,Validate);
        var last = flat.Data(1);
        flat.Publish(1,new SlotMeta{name="test"},flat.Working,Validate);
        Test(last!=flat.Data(1) && flat.Read(1).meta.name=="test","save and replace");
        last = flat.Data(1);
        var undo = flat.PublishTransfer(1,new SlotMeta{name="received"},store.Data(2),Validate);
        flat.PrepareLoad(1,Validate);
        Test(last!=flat.Data(1) && flat.Read(1).meta.name=="received" && !Directory.GetFiles(flat.LegacyRoot,"*.sv").Any(),"handoff load isolated");
        undo();
        Test(last==flat.Data(1) && flat.Read(1).meta.name=="test","handoff undo");
        var mixed = new SaveSlotStore(Combine(args[0],"mixed-flat"));
        Copy(args[2],Combine(mixed.LegacyRoot,"mp_save"),true);
        Copy(args[2],Combine(mixed.LegacyRoot,"mp_save","slots","slot1","current"),true);
        Json(Combine(mixed.LegacyRoot,"mp_save","slots","slot1","current.json"),new {generation="current"});
        foreach (string f in new[]{"world_tiles.bin","world_fluid.bin","world_objects.bin"})
            File.Delete(Combine(mixed.LegacyRoot,"mp_save",f));
        new LegacyMigration(mixed,Validate).Run();
        Test(mixed.Ids.Length==1,"obsolete flat mp ignored when slots exist");
    }
}
