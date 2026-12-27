$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$code = Get-Content "$PSScriptRoot/../ScavPrototypeMP/Compatibility/UnloadPhysicsPhase.cs" -Raw
$code = $code.Substring($code.IndexOf('internal static class UnloadPhysicsPhase')).Split('[HarmonyPatch')[0]
Add-Type @"
using System;
static class Net {public static bool IsRunning=true;}
enum RigidbodyType2D {Static,Dynamic}
class Rigidbody2D { public bool simulated; public RigidbodyType2D bodyType; }
class Collider2D {
    public Item owner;
    public bool enabled;
    public Rigidbody2D attachedRigidbody=>owner.rb;
    public T GetComponentInParent<T>(bool include) where T:class=>owner as T;
}
class Item {
    public Rigidbody2D rb=new();
    public Item transform=>this;
    public object parent;
    public Collider2D[] parts;
    public T[] GetComponentsInChildren<T>(bool include)=>parts as T[];
}
$code
    internal static void Run(){
        var bag=new Item();
        var own=new Collider2D{owner=bag};
        var nested=new Collider2D{owner=new Item(),enabled=true};
        bag.parts=new[]{own,nested};
        bag.parent=new object();
        var state=Capture(bag);
        bool untouched=nested.enabled;
        nested.enabled=false;
        Restore(state,true);
        if(!untouched || nested.enabled || own.enabled || bag.rb.simulated || bag.rb.bodyType!=RigidbodyType2D.Static)
            throw new Exception("hand or nested item affected");
        state=Capture(bag);
        bag.parent=null;
        Restore(state,false);
        if(own.enabled || bag.rb.simulated || nested.enabled) throw new Exception("exception rollback");
        Restore(Capture(bag),true);
        if(!own.enabled || !bag.rb.simulated || nested.enabled || bag.rb.bodyType!=RigidbodyType2D.Dynamic)
            throw new Exception("world drop");
        Net.IsRunning=false;
        if(Capture(bag)!=null) throw new Exception("offline");
        Console.WriteLine("PASS nested, hand, exception, world, offline");
    }
}
public class PhysicsCases { public static void Run()=>UnloadPhysicsPhase.Run(); }
"@
[PhysicsCases]::Run()
