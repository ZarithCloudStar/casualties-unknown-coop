#if FULLGAME
using System;
using System.Reflection;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;

namespace Together;

// BuildingEntity.CheckDamage creates Special/CrystalBreakParticle and plays
// crystalshatter for every specialShatter building (ordinary crystals and
// crystals with effects). The client's PlayDeathOnce only ran when it had the
// local object and saw its health fall, so a client outside the host's building
// sync range missed the visual entirely. Broadcast the presentation event from
// the host's authoritative death instead; it does not depend on the client
// having a local BuildingEntity alive.
[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.CheckDamage))]
internal static class CrystalShatterSync {
    static readonly FieldInfo DidDestroyField = AccessTools.Field(typeof(BuildingEntity), "didDestroyRoutine");

    static bool Prefix(BuildingEntity __instance) {
        if (!Net.IsRunning || !Net.IsServer || __instance == null ||
            !__instance.specialShatter || __instance.indestructible) return true;
        if (__instance.GetHealth() >= 0.5f) return true;
        try {
            if ((bool)DidDestroyField.GetValue(__instance)) return true;
        } catch {
            return true;
        }
        if (!__instance.TryGetComponent(out SpriteRenderer sprite) || sprite.sprite == null) return true;

        var writer = Net.CreateWriter(NetmsgId.CLIENT_CrystalShatter);
        writer.Put((Vector2)__instance.transform.position);
        writer.Put(__instance.transform.eulerAngles.z);
        Color color = sprite.color;
        writer.Put(color.r); writer.Put(color.g); writer.Put(color.b); writer.Put(color.a);
        writer.Put(__instance.id ?? string.Empty);
        writer.Put(sprite.sprite.name ?? string.Empty);
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, writer, ServerMain.AllClientIdsExceptHost);
        return true;
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_CrystalShatter)]
    static void Receive(knetid _, NetDataReader reader) {
        reader.Get(out Vector2 position);
        float rotation = reader.GetFloat();
        Color color = new Color(reader.GetFloat(), reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        string id = reader.GetString();
        string spriteName = reader.GetString();
        if (!Net.IsClient) return;

        Sprite sprite = null;
        if (!string.IsNullOrEmpty(id)) {
            GameObject prefab = Resources.Load<GameObject>(id);
            if (prefab != null && prefab.TryGetComponent(out SpriteRenderer prefabSprite) && prefabSprite.sprite != null)
                sprite = prefabSprite.sprite;
        }
        if (sprite == null && !string.IsNullOrEmpty(spriteName))
            sprite = Resources.Load<Sprite>(spriteName);
        PlayBreak(position, Quaternion.Euler(0f, 0f, rotation), sprite, color);
    }

    static void PlayBreak(Vector2 position, Quaternion rotation, Sprite sprite, Color color) {
        var prefab = Resources.Load("Special/CrystalBreakParticle") as GameObject;
        if (prefab != null) {
            var effect = UnityEngine.Object.Instantiate(prefab, position, rotation);
            if (effect != null && effect.TryGetComponent(out ParticleSystem particles)) {
                if (sprite != null) {
                    var shape = particles.shape;
                    shape.texture = sprite.texture;
                    shape.sprite = sprite;
                }
                var main = particles.main;
                main.startColor = color;
                particles.Play();
            }
        }
        Sound.Play("crystalshatter", position, false, true);
    }
}
#endif
