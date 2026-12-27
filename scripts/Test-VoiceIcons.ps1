param([ValidateSet('ShipFullgame','PlaytestFullgame')]$Configuration='ShipFullgame',[string]$GamePath='build/feedback-refs')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$root = Split-Path $PSScriptRoot -Parent
Add-Type -Path "$GamePath/BepInEx/core/Mono.Cecil.dll"
$asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$root/build/coop4-$Configuration/CasualtiesMP.dll")
try {
    $resources = @{}
    foreach ($item in $asm.MainModule.Resources) { $resources[$item.Name] = $item }
    foreach ($suffix in @('',0,1,2,3,4)) {
        $file = "voicechaticon$suffix.png"
        $bytes = $resources["Together.assets.textures.$file"].GetResourceData()
        if ($bytes.Length -lt 32 -or [BitConverter]::ToString($bytes,0,8) -ne '89-50-4E-47-0D-0A-1A-0A' -or
            ![Linq.Enumerable]::SequenceEqual($bytes,[IO.File]::ReadAllBytes("$root/ScavPrototypeMP/assets/textures/$file"))) {
            throw "Bad embedded icon $file"
        }
    }
    foreach ($name in 'EN','es-ES','ko-KR','ru-RU','zh-CN','zh-TW') {
        $bytes = $resources["Together.assets.locale.$name.json"].GetResourceData()
        $table = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -AsHashtable
        foreach ($suffix in '','_desc','self','self_desc') {
            if (!$table["casualtiestogether_setting_ui_showvoicechatoverhead$suffix"]) { throw "Missing $name text $suffix" }
        }
    }
} finally { $asm.Dispose() }

# Exercise the production decision, status renderer and JSON settings without Unity or a microphone.
$voice = Get-Content "$root/ScavPrototypeMP/Content/Voicechat.cs" -Raw
$menu = Get-Content "$root/ScavPrototypeMP/UI/UIMainMenu.cs" -Raw
$icons = Get-Content "$root/ScavPrototypeMP/Content/CharStatusVisuals.cs" -Raw
function Get-VoiceTestClass($source, $name) {
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $type = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.ValueText -eq $name
    }
    $type.ToString()
}
$decision = Get-FeedbackMethod Content/Voicechat.cs TryGetVoiceIcon
$attributes = Get-VoiceTestClass $menu SettingDeclarerThingyBaseAttribute
$boolAttr = Get-VoiceTestClass $menu SettingDeclarerThingyBoolAttribute
$options = Get-VoiceTestClass $voice IconOptions
$toggles = [regex]::Match($voice,'(?ms)^\[SettingDeclarerThingyBool\("setting_ui_showvoicechatoverhead"\).*?icon_overhead_hide_self = .*?;').Value
$icon = Get-VoiceTestClass $icons VoiceStatusIcon
$settings = Get-FeedbackSettingsSource
$refs = @("$PSHOME/Newtonsoft.Json.dll") + (Get-ChildItem "$PSHOME/ref/*.dll").FullName
Add-Type -ReferencedAssemblies $refs -CompilerOptions '/nowarn:8981,1701' -TypeDefinition @"
using System.Reflection;
$settings
$attributes
$boolAttr
class Voicechat {
    $toggles
    internal static bool VCRULE_enabled = true, IS_RECORDING, ENABLE_LOCAL_LOOPBACK, always, disabled;
    internal static bool IsMicModeAlwaysOn() => always;
    internal static bool IsMicModeDisabled() => disabled;
    internal static float AlwaysOn_TimeBelowTreshold, MINIMUM_VOLUME_TRESHOLD_TIME = .5f, my_output_volume, my_listener_volume = 1;
}
record Sprite(int level);
record struct Color(float r,float g,float b,float a);
class SpriteRenderer { public Sprite sprite; public Color color; }
static class Mathf { public static float Clamp01(float x) => Math.Clamp(x,0,1); }
class ConfigEntry<T>(T value) { public T Value = value; }
class Plugin {
    public static Plugin main = new();
    public Plugin Config => this;
    public ConfigEntry<T> Bind<T>(string category, string key, T value, string description) => new(value);
}
$options
static class CoopModAssets {
    public static Sprite voicechaticon = new(-1);
    public static Sprite[] voiceLevels = Enumerable.Range(0,5).Select(i => new Sprite(i)).ToArray();
}
class Player { public bool IsLocal; public Color playerColor = new(1,0,0,1); public Output vc_output; }
class Output {
    public Player plr;
    public float cur_volume_output, custom_volume_set = 1;
    $decision
}
interface ICharacterStatusIcon {}
class NetBody { public Player plr; public bool IsPlayer => plr != null; public NetBody body => this; public bool alive = true; }
class CharStatusVisuals { public NetBody netbody = new(); }
$icon
public static class VoiceChecks {
    static void Check(bool ok,string test) { if (!ok) throw new Exception(test); }
    static void Persist(string fieldName,bool value) {
        var field = typeof(Voicechat).GetField(fieldName);
        var attr = field.GetCustomAttribute<SettingDeclarerThingyBoolAttribute>();
        attr.default_value = field.GetValue(null);
        attr.Save(field,value);
        SettingsJsonThing.Flush(true);
        field.SetValue(null,!value);
        SettingsJsonThing.json.Load();
        attr.Get(field);
        Check((bool)field.GetValue(null) == value,fieldName);
    }
    public static void Run(string path) {
        Application.persistentDataPath = path;
        var visual = new CharStatusVisuals();
        var icon = new VoiceStatusIcon();
        var renderer = new SpriteRenderer();
        icon.Create(visual,renderer);
        Check(icon.DisappearCondition(),"no player");
        var player = visual.netbody.plr = new Player();
        var output = player.vc_output = new Output { plr = player };
        void Level(float peak,int expected) {
            output.cur_volume_output = peak;
            Check(icon.AppearCondition(),"visible");
            icon.Update();
            Check(renderer.sprite.level == expected && renderer.color.r == 1 && renderer.color.a >= .3f,"level " + expected);
        }
        Check(icon.DisappearCondition(),"silent");
        Level(.1f,0); Level(.101f,1); Level(.25f,1); Level(.251f,2); Level(.6f,2); Level(.61f,3);
        output.custom_volume_set = 0;
        Check(icon.DisappearCondition(),"individual mute");
        output.custom_volume_set = 2;
        Voicechat.my_listener_volume = 0;
        Check(icon.DisappearCondition(),"listener muted");
        Voicechat.my_listener_volume = 1;
        Level(.7f,3);
        IconOptions.Overdrive.Value = 1;
        Level(.5f,3); Level(.51f,4);
        IconOptions.ScaleCustom.Value = false;
        Level(.51f,2);
        IconOptions.OverheadDynamic.Value = false;
        Level(.1f,3);
        Persist(nameof(Voicechat.icon_overhead_hide_others),true);
        Check(icon.DisappearCondition(),"hide others");
        Check(output.TryGetVoiceIcon(false,out var menu,out _) && menu.level == -1,"menu independent");
        IconOptions.MenuDynamic.Value = true;
        Check(output.TryGetVoiceIcon(false,out menu,out _) && menu.level == 0,"dynamic menu");
        player.IsLocal = true;
        Voicechat.IS_RECORDING = true;
        Check(icon.DisappearCondition(),"default hide self");
        Persist(nameof(Voicechat.icon_overhead_hide_self),false);
        Check(icon.AppearCondition(),"push to talk");
        Voicechat.always = true;
        Voicechat.AlwaysOn_TimeBelowTreshold = .5f;
        Check(icon.AppearCondition(),"always-on grace");
        Voicechat.AlwaysOn_TimeBelowTreshold = .501f;
        Check(icon.DisappearCondition(),"always-on silence");
        Voicechat.AlwaysOn_TimeBelowTreshold = 0;
        Voicechat.my_output_volume = 1.1f;
        Level(0,4);
        Voicechat.ENABLE_LOCAL_LOOPBACK = true;
        Check(icon.DisappearCondition(),"loopback only");
        Voicechat.ENABLE_LOCAL_LOOPBACK = false;
        Voicechat.IS_RECORDING = false;
        Check(icon.DisappearCondition(),"recording stopped");
        Voicechat.IS_RECORDING = true;
        Voicechat.disabled = true;
        Check(icon.DisappearCondition(),"mic off");
        Voicechat.disabled = false;
        Voicechat.VCRULE_enabled = false;
        Check(icon.DisappearCondition(),"room rule");
        Voicechat.VCRULE_enabled = true;
        visual.netbody.alive = false;
        Check(icon.DisappearCondition(),"dead");
    }
}
"@
$dir = New-Item -ItemType Directory "$root/build/coop4-tests/voice-$([guid]::NewGuid())"
[Together.VoiceChecks]::Run($dir.FullName)
"PASS $Configuration voice icons, 6 PNGs, 6 locales, JSON reload, self/others, levels, overdrive, menu, silence and disabled states"
