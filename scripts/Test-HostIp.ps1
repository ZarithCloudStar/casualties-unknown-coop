$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$dir = New-Item -ItemType Directory "$PSScriptRoot/../build/coop4-tests/ip-$([guid]::NewGuid())"
$refs = @("$PSHOME/Newtonsoft.Json.dll") + (Get-ChildItem "$PSHOME/ref/*.dll").FullName
$config = Get-FeedbackSettingsSource
$parse = Get-FeedbackMethod Net/Net.cs TryParseIPPORT
$methods = 'SetCommandLineIpPort','GetHostIpPort','EditHostIpPort','CanRememberHostIpPort' |
    ForEach-Object { Get-FeedbackMethod UI/UIMainMenu.cs $_ }
$ui = Get-Content "$PSScriptRoot/../ScavPrototypeMP/UI/UIMainMenu.cs" -Raw
$plugin = Get-Content "$PSScriptRoot/../ScavPrototypeMP/Plugin.cs" -Raw
if ($ui -notmatch 'if \(edited != address\) EditHostIpPort\(edited\)' -or
    $ui -notmatch 'USERINPUT_IPPORT = GetHostIpPort\(\);\s*TransportLiteNetLib.OnWantToConnect\(USERINPUT_IPPORT, Net.NetType.Host\)' -or
    $ui -notmatch 'TransportLiteNetLib.OnWantToConnect\(USERINPUT_IPPORT, Net.NetType.Client\)' -or
    $plugin -notmatch '(?s)"--mp-ip-port"[^}]*UIMainMenu.SetCommandLineIpPort\(arg\)') {
    throw 'Missing host edit, direct connect or command-line hook'
}
Add-Type -ReferencedAssemblies $refs -CompilerOptions '/nowarn:8981,1701' -TypeDefinition @"
$config
public static class HostIpTests {
    static class Net {
        public const string IP_LOCALHOST_IPv4 = "127.0.0.1";
        public const ushort DEFAULT_PORT = 7790;
        $parse
    }
    const string HostIpPortKey = "LastHostIpPort";
    static string hostIpPort, USERINPUT_IPPORT;
    $($methods -join "`n")
    static void Restart(string expected) {
        SettingsJsonThing.Flush(true);
        SettingsJsonThing.json.Load();
        hostIpPort = null;
        USERINPUT_IPPORT = "127.0.0.1:7790";
        if (GetHostIpPort() != expected || USERINPUT_IPPORT != "127.0.0.1:7790")
            throw new Exception("wrong host or client default after restart: " + expected);
    }
    public static void Run(string dir) {
        Application.persistentDataPath = dir;
        Restart("127.0.0.1:7790");
        foreach (string address in new[]{"192.0.2.1:8888","[2001:db8::1]:8811","host.example","0.0.0.0:7790"}) {
            EditHostIpPort(address);
            Restart(address);
            USERINPUT_IPPORT = "198.51.100.1:7800";
            if (GetHostIpPort() != address) throw new Exception("join replaced host input");
            hostIpPort = null;
            SetCommandLineIpPort("203.0.113.1:9000");
            if (GetHostIpPort() != "203.0.113.1:9000" || USERINPUT_IPPORT != GetHostIpPort())
                throw new Exception("command line lost");
            Restart(address);
            foreach (string bad in new[]{"","  ","bad address","192.0.2.1:65536","192.0.2.1:invalid"}) {
                EditHostIpPort(bad);
                if (GetHostIpPort() != bad) throw new Exception("edit hidden from normal validation");
                Restart(address);
            }
        }
        SettingsJsonThing.json.SetString(HostIpPortKey, "192.0.2.1:99999");
        SettingsJsonThing.FlushNow();
        Restart("127.0.0.1:7790");
    }
}
"@
[Together.HostIpTests]::Run($dir.FullName)
'PASS host IP JSON reload, CLI precedence, join isolation, invalid edits and default fallback'
