$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$load = Get-FeedbackMethod Compatibility/SaveSlots.cs ApplyPreparedSettings
$dir = New-Item -ItemType Directory "$PSScriptRoot/../build/coop4-tests/rules-$([guid]::NewGuid())"
$refs = @("$PSHOME/Newtonsoft.Json.dll") + (Get-ChildItem "$PSHOME/ref/*.dll").FullName
Add-Type -ReferencedAssemblies $refs -TypeDefinition @"
using System;
using System.IO;
using Newtonsoft.Json.Linq;
public static class SlotRuleTests {
    public struct MultiplayerGameRules { public bool SpeechImpairedChat; }
    static class Multiplayer { public static MultiplayerGameRules rules; }
    static class Net { public static bool IsDedicatedServer; }
    static class SavesystemPatch { public const string mpsaveheaderfile = "mp_rules.json"; }
    static class WorldMP { public static void ApplyRunSettings(int n) { applied = n; } }
    static class log { public static void l(string s) {} }
    static int applied, loading;
    static string DirectoryPath;
    static int ReadRoot(string path) => 42;
    static int ReadRunSettings(int root) => root;
    $load
    public static void Run(string dir) {
        DirectoryPath = dir;
        File.WriteAllText(Path.Combine(dir,"mp_rules.json"), @"{""RULES"":{""SpeechImpairedChat"":true}}");
        foreach (int slot in new[]{1,2,-1}) {
            loading = slot;
            applied = 0;
            Net.IsDedicatedServer = false;
            Multiplayer.rules.SpeechImpairedChat = false;
            ApplyPreparedSettings();
            if (applied != 42 || Multiplayer.rules.SpeechImpairedChat)
                throw new Exception("slot replaced lobby/transfer rules or lost run settings");
        }
        Net.IsDedicatedServer = true;
        ApplyPreparedSettings();
        if (!Multiplayer.rules.SpeechImpairedChat) throw new Exception("dedicated load changed");
    }
}
"@ -CompilerOptions '/nowarn:8981,1701'
[SlotRuleTests]::Run($dir.FullName)
'PASS lobby rules survive slot loads and working checkpoint recovery, dedicated load unchanged'
$menu = 'UI/UIMainMenu.cs'
$methods = 'RememberMenuRules','RememberRulePreset','RestoreLastRulePreset' | ForEach-Object { Get-FeedbackMethod $menu $_ }
$ui = Get-Content "$PSScriptRoot/../ScavPrototypeMP/$menu" -Raw
if ($ui -notmatch 'ExecuteCommandAdminNoLog\("resetrules"\);\s*RememberMenuRules\(\);' -or
    $ui -notmatch 'Multiplayer.ApplyGameRules\(\);\s*RememberMenuRules\(\);') { throw 'Reset/edit hooks missing' }
$config = Get-FeedbackSettingsSource
Add-Type -ReferencedAssemblies $refs -CompilerOptions '/nowarn:8981,1701' -TypeDefinition @"
$config
public static class MenuRuleTests {
    struct MultiplayerGameRules {
        public bool SpeechImpairedChat = true;
        public byte VoicechatQuality = 4;
        public float PVPDamageMultiplier = 1f;
        public ushort AutoMinPlrsToStart = 2;
        public MultiplayerGameRules() {}
    }
    static class Util { public static bool world; public static bool IsInWorld() => world; }
    static class Net { public static bool IsRunning, client; }
    static class Multiplayer {
        public static MultiplayerGameRules rules = new();
        public static JsonPresetsSaver<MultiplayerGameRules> RulesSaver;
        public static void ApplyGameRules() { applied++; }
        public static bool IsNetworkActiveAndIsClient() => Net.IsRunning && Net.client;
    }
    const string LastRulePresetKey = "LastRulePreset", MenuRulesKey = "HostMenuRules";
    static int _GUI____RenderRuleField_PresetChosen, applied;
    static string _GUI____RenderRuleField_PresetName;
    $($methods -join "`n")
    static void Reload() {
        Net.IsRunning = false;
        SettingsJsonThing.FlushNow();
        SettingsJsonThing.json.Load();
        Multiplayer.RulesSaver.Load();
        Multiplayer.rules = new();
        applied = 0;
        RestoreLastRulePreset();
        if (applied != 1) throw new Exception("not applied");
    }
    public static void Run(string dir) {
        Application.persistentDataPath = dir;
        Multiplayer.RulesSaver = new("mp_rule_presets.json");
        Multiplayer.RulesSaver.SetData("A", new());
        Multiplayer.RulesSaver.Save();
        RememberRulePreset("A");
        Reload();
        if (_GUI____RenderRuleField_PresetChosen != 1) throw new Exception("preset");
        Net.IsRunning = true;
        Multiplayer.rules = new() { SpeechImpairedChat=false, VoicechatQuality=3, PVPDamageMultiplier=1.5f, AutoMinPlrsToStart=8 };
        RememberMenuRules();
        SettingsJsonThing.Flush(true);
        SettingsJsonThing.json.Load();
        if (!SettingsJsonThing.json.HasKey(MenuRulesKey)) throw new Exception("missing working copy");
        Multiplayer.rules = new();
        RestoreLastRulePreset();
        if (!Multiplayer.rules.SpeechImpairedChat) throw new Exception("live lobby overwritten");
        Util.world = true;
        RememberMenuRules();
        Util.world = false;
        Net.client = true;
        RememberMenuRules();
        RememberRulePreset("A");
        Reload();
        var r = Multiplayer.rules;
        if (r.SpeechImpairedChat || r.VoicechatQuality != 3 || r.PVPDamageMultiplier != 1.5f || r.AutoMinPlrsToStart != 8 ||
            _GUI____RenderRuleField_PresetChosen != 0 || !Multiplayer.RulesSaver.GetData("A").SpeechImpairedChat)
            throw new Exception("host edit lost or named preset changed");
        Multiplayer.rules = new();
        RememberMenuRules();
        Reload();
        if (!Multiplayer.rules.SpeechImpairedChat || Multiplayer.rules.VoicechatQuality != 4)
            throw new Exception("reset lost");
    }
}
"@
[Together.MenuRuleTests]::Run($dir.FullName)
'PASS edit, JSON reload, reset, named preset, running lobby, client and in-world isolation'
