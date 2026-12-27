$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"

# Run the actual guards before allowing the stand-in physics or sequence window to run.
$finite = Get-FeedbackMethod Util.cs IsFinite
$receiver = Get-FeedbackMethod ServerMain.cs ServerReceiver__ClientCharacterSyncUpdate
$teleport = Get-FeedbackMethod Player.cs Server_TeleportCharacter
$pose = [regex]::Match($receiver, '(?s)reader.Get\(out ClientToServer_NetBodySyncPacket pack\);(.*?)if \(Util.IsWorldGenerated').Groups[1].Value
$move = [regex]::Match($teleport, '(?s)Vector2 pos\) \{(.*?)if \(Util.IsInWorld').Groups[1].Value
$sync = Get-Content "$PSScriptRoot/../ScavPrototypeMP/SyncSystems/CharSync.cs" -Raw
$window = [regex]::Match($sync, '(?ms)^internal struct PoseWindow .*?^\}').Value
$medical = Get-Content "$PSScriptRoot/../ScavPrototypeMP/SyncSystems/Medical.cs" -Raw
$tuft = [regex]::Match($medical, '(?ms)^if \(force > body.jumpSpeed \* 1.66f\) \{.*?^\}').Value
$version = Get-FeedbackMethod UI/UIMainMenu.cs CanOpenMpMenu
$minimum = (Select-String -Path "$PSScriptRoot/../ScavPrototypeMP/UI/UIMainMenu.cs" -Pattern 'static readonly Version MinimumCoreLibVersion').Line
$preview = Get-FeedbackMethod Patches/SavesystemPatch.cs RefreshMainMenuSavePreview
foreach ($block in @($pose,$move,$window,$tuft,$version,$minimum,$preview)) {
    if ([string]::IsNullOrWhiteSpace($block)) { throw 'Missing production guard' }
}
Add-Type -TypeDefinition @"
#define RELEASE
using System;
public record struct Vector2(float x, float y);
public static class BatchDChecks {
    $finite
    $window
    static PoseWindow window;
    static int accepted, moved;
    record struct Packet(Vector2 pos, Vector2 targetLookPos, Vector2 velocity);
    static void Receive(Packet pack, uint sequence) {
        $pose
        if (window.Accept(1, sequence, 1)) accepted++;
    }
    static void Teleport(Vector2 pos) {
        $move
        moved++;
    }
    class AnyDataContainerComponent {
        double? last;
        public double GetOrDefault(string key, double fallback) => last ?? fallback;
        public void Set(string key, double value) => last = value;
        public AnyDataContainerComponent GetOrAddComponent<T>() => this;
    }
    static class Time { public static double realtimeSinceStartupAsDouble; }
    static class body {
        public const float jumpSpeed = 1;
        public static int count;
        public static void DoFurTuft() => count++;
    }
    static void Impact(AnyDataContainerComponent l, float force, double time) {
        Time.realtimeSinceStartupAsDouble = time;
        $tuft
    }
    $minimum
    $version
    class Button { public bool interactable; }
    class PreRunScript {
        public static PreRunScript instance = new();
        public Button loadButton = new();
    }
    static class Net { public static bool IsRunning, IsServer; }
    static bool save;
    static bool HasMultiplayerSaveFile() => save;
    $preview
    public static void Run() {
        Receive(default, 1);
        foreach (float value in new[]{float.NaN, float.PositiveInfinity, float.NegativeInfinity}) {
            foreach (var v in new[]{new Vector2(value,0),new Vector2(0,value)}) {
                Receive(new(v,default,default), 3);
                Receive(new(default,v,default), 3);
                Receive(new(default,default,v), 3);
                Teleport(v);
            }
        }
        if (accepted != 1 || moved != 0) throw new Exception("non-finite coordinates escaped");
        Receive(default, 2);
        Receive(default, 2);
        Teleport(new(-2,3));
        if (accepted != 2 || moved != 1) throw new Exception("pose sequence or valid move");
        var limb = new AnyDataContainerComponent();
        Impact(limb,1,0); Impact(limb,2,0); Impact(limb,2,.399);
        Impact(new(),2,.399); Impact(limb,2,.401);
        if (body.count != 3) throw new Exception("tuft cooldown");
        if (CanOpenMpMenu(null) || CanOpenMpMenu(new Version(1,1,99)) ||
            !CanOpenMpMenu(new Version(1,2)) || !CanOpenMpMenu(new Version(1,2,0,0)) ||
            !CanOpenMpMenu(new Version(2,0))) throw new Exception("CUCoreLib gate");
        foreach (bool has in new[]{false,true}) {
            save = has;
            for (int role = 0; role < 3; role++) {
                Net.IsRunning = role != 0; Net.IsServer = role == 1;
                RefreshMainMenuSavePreview();
                if (PreRunScript.instance.loadButton.interactable != (role == 0 || role == 1 && has))
                    throw new Exception("load button");
            }
        }
    }
}
"@
[BatchDChecks]::Run()
'PASS D-01 non-finite x/y, sequence recovery and teleport, D-02 per-limb cooldown, D-03 release versions, D-07 Load roles'

$localeDir = "$PSScriptRoot/../ScavPrototypeMP/assets/locale"
$english = Get-Content "$localeDir/EN.json" -Raw | ConvertFrom-Json -AsHashtable
$bindings = @($english.Keys | Where-Object { $_.StartsWith('casualtiestogether_gameset_') })
if ($bindings -notcontains 'casualtiestogether_gameset_teammatelist') { throw 'Missing teammate list binding' }
foreach ($file in Get-ChildItem "$localeDir/*.json") {
    $table = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable
    foreach ($key in $bindings) {
        if ([string]::IsNullOrWhiteSpace($table[$key])) { throw "Missing $key in $file" }
    }
}
"PASS D-05 all $($bindings.Count) multiplayer keybind labels in every embedded locale"
