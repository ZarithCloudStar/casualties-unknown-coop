#if FULLGAME
using System.Reflection;
using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;

namespace Together;

// Native 1.1 CactusScript only applies damage from the local collision.
// A client's predicted limb wound is not authoritative and is overwritten by
// CLIENT_HealthSync, so a quick touch can disappear. Keep client prediction for
// responsiveness, but also send a claim; the host applies the one authoritative
// 0.5-second Cactus hit and syncs the result.
[HarmonyPatch(typeof(CactusScript), nameof(CactusScript.OnCollisionStay2D))]
internal static class CactusContactPatch {
    static readonly FieldInfo LastHitField = AccessTools.Field(typeof(CactusScript), "lastHit");

    static float LastHit(CactusScript cactus) => (float)LastHitField.GetValue(cactus);
    static void SetLastHit(CactusScript cactus, float value) => LastHitField.SetValue(cactus, value);

    static bool Prefix(CactusScript __instance, Collision2D collision) {
        if (!Net.IsRunning) return true;
        if (collision == null || !Utils.GetBody(collision.gameObject, out var body) || body == null) return false;

        if (Net.IsClient) {
            // Only the client that owns the body may claim. Remote bodies are
            // simulated authoritatively by the host, not here.
            if (!Util.IsBodyLocal(body)) return false;
            if (JoinSpawnProtection.BlocksDamage(body)) return false;
            if (Time.time - LastHit(__instance) < 0.5f) return true; // let native apply its cooldown
            SendClaim(__instance);
            return true; // local prediction remains responsive; host result overwrites it
        }

        if (!Net.IsServer) return true;
        if (JoinSpawnProtection.BlocksDamage(body)) return false;
        // Host-local bodies keep the native path. Client bodies must come
        // through the claim below so a remote collision is not missed.
        return Util.IsBodyLocal(body);
    }

    static void SendClaim(CactusScript cactus) {
        if (!NetObjectRegistry.TryGetSyncInfo(cactus, out var si) || si == null) return;
        var writer = Net.CreateWriter(NetmsgId.SERVER_CactusContact);
        writer.Put(si.syncId);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    [ServerReceiver((byte)NetmsgId.SERVER_CactusContact)]
    static void ReceiveClaim(knetid client, NetDataReader reader) {
        reader.Get(out knetid id);
        if (!Net.IsServer || !NetObjectRegistry.TryGetSyncInfo(id, out var si) || si == null ||
            si.go == null || !si.go.TryGetComponent(out CactusScript cactus) || !cactus.gameObject.activeInHierarchy ||
            !ScavPlayer.TryGetPlayerAndNetBodyFromClientId(client, out _, out var nb) || nb?.body == null) return;

        var body = nb.body;
        if (JoinSpawnProtection.BlocksDamage(body) || !Near(cactus, body)) return;
        Apply(cactus, body);
    }

    static bool Near(CactusScript cactus, Body body) {
        if (KM.DistanceCheck(cactus, body, 32f)) return true;
        if (body.TryGetNetBody(out var nb) && nb.plr != null && nb.plr.ServerPlayerState?.last_client_position is Vector2 reported)
            return KM.DistanceCheck((Vector2)cactus.transform.position, reported, 32f);
        return false;
    }

    static void Apply(CactusScript cactus, Body body) {
        if (cactus == null || body == null || Time.time - LastHit(cactus) < 0.5f) return;
        if (cactus.TryGetComponent(out BuildingEntity building) && building.health <= 0f) return;

        SetLastHit(cactus, Time.time);
        Vector2 away = ((Vector2)(body.transform.position - cactus.transform.position)).normalized;
        body.SetVelocity(Vector2.Lerp(body.rb.velocity, away * 15f, 0.6f));

        Limb limb = Utils.PickRandom<Limb>(body.limbs);
        limb.pain += 30f;
        limb.skinHealth -= 10f;
        limb.bleedAmount += 2f;
        if (limb.shrapnel == 0) limb.shrapnel = 1;
        body.DoGoreSound();

        if (building != null) building.health -= 10f;
        if (body.TryGetNetBody(out var nb)) MedicalSync.Server_QueueSendCharacterHealth(nb, true);
        if (NetObjectRegistry.TryGetSyncInfo(cactus, out var si) && si != null) si.WriteObjectIntoPacket();
    }
}
#endif
