$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$check = Get-FeedbackMethod Content/TrustList.cs SleepAllowed
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
public static class SleepTests {
    enum ProfileSleep { HostDecision, Enabled, Disabled }
    internal class Body {}
    internal class ScavPlayer { public bool IsLocal; public (ushort id, int unused) playerId = (7,0); }
    class Policy {
        public ProfileSleep Sleep;
        public Dictionary<ushort,ProfileSleep> SleepRows = new();
    }
    static class Net { public static bool IsRunning, IsServer; }
    static class Multiplayer { public static Rules rules = new(); public class Rules { public bool DisableSleep; } }
    static class ProfilePreferences { public static ProfileSleep Sleep; }
    static Dictionary<ScavPlayer,Policy> received = new();
    static Policy view;
    static ScavPlayer PlayerFor(Body body) => null;
    static void EnsureSession() { if (!Net.IsRunning) throw new Exception("offline session access"); }
    $check
    public static void Run() {
        var local = new ScavPlayer { IsLocal = true };
        var remote = new ScavPlayer();
        foreach (bool server in new[]{true,false})
        foreach (bool disabled in new[]{true,false}) {
            Net.IsServer = server;
            Multiplayer.rules.DisableSleep = disabled;
            Net.IsRunning = false;
            ProfilePreferences.Sleep = ProfileSleep.Disabled;
            if (!SleepAllowed(new Body()) || !SleepAllowed(local)) throw new Exception("single player blocked");
            Net.IsRunning = true;
            received.Clear();
            view = new Policy();
            if (SleepAllowed(remote) == disabled || SleepAllowed(new Body()) == disabled)
                throw new Exception("missing policy must follow host");
            foreach (ProfileSleep setting in Enum.GetValues(typeof(ProfileSleep))) {
                ProfilePreferences.Sleep = setting;
                if (server) received[remote] = new Policy { Sleep = setting };
                else view.SleepRows[remote.playerId.id] = setting;
                bool expected = setting == ProfileSleep.HostDecision ? !disabled : setting == ProfileSleep.Enabled;
                if (SleepAllowed(local) != expected || SleepAllowed(remote) != expected)
                    throw new Exception($"server={server} disabled={disabled} preference={setting}");
            }
        }
    }
}
"@
[SleepTests]::Run()
'PASS offline sleeping bag, host, client, late join and all profile sleep settings'
