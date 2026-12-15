using CasualtiesTogetherUtils;
using LiteNetLib.Utils;
using System.Collections.Generic;
using Together;
using Unity.VisualScripting;
using UnityEngine;


namespace Together;




// One window per body. The server validates session and entity identity before
// advancing it. Ignored packets still consume their sequence to prevent replay.
internal struct PoseWindow {
    ulong session;
    uint lastSequence;
    double receivedAt, ignoreUntil, handUntil;
    bool live;

    public void IgnoreUntil(double until) => ignoreUntil = System.Math.Max(ignoreUntil, until);

    public bool Accept(ulong currentSession, uint sequence, double now) {
        if (currentSession == 0) return false;
        if (session == currentSession) {
            if (unchecked((int)(sequence - lastSequence)) <= 0) return false;
        } else {
            if (session != 0) handUntil = 0;
            session = currentSession;
            live = false;
        }
        lastSequence = sequence;
        if (now < ignoreUntil) return false;
        receivedAt = now;
        live = true;
        return true;
    }

    public bool TryExpire(double now) {
        if (!live || now - receivedAt <= 0.15) return false;
        live = false;
        return true;
    }

    public void ProtectHand(double until) => handUntil = until;

    public bool AllowHand(bool matches, double now) {
        if (!matches && now < handUntil) return false;
        handUntil = 0;
        return true;
    }
}

public partial struct ClientToServer_NetBodySyncPacket : INetSerializeByMemcpy {
public ulong Session;
public uint Sequence;
public knetid Actor;
public byte ActorVersion;


public bool crouching;
public bool offHand;

public bool standing;
public bool is_piggyback;
public knetid piggyback;
public bool climbing;
private byte facing;
internal bool? FacingRight => facing == 1 ? true : facing == 2 ? false : null;

public Vector2 pos;
public Vector2 targetLookPos;

public SByteScalarVec2 compressedmoveDir;
public Vector2 moveDir { get { return compressedmoveDir; } set { compressedmoveDir = (SByteScalarVec2)value; } }

public Vector2_4byte_200 velocity;


public bool Matches(ulong session, knetid actor, byte version) =>
    Session != 0 && Session == session && Actor.Equals(actor) && ActorVersion == version;

public void WritePiggyback(NetBody b) {
is_piggyback = b.piggybacking_on != null && b.piggybacking_on.syncBody != null;
if (is_piggyback) {
piggyback = b.piggybacking_on.netId;
}
}
public bool IncludeRagData() {
return !this.standing && !this.is_piggyback;
}

internal static Vector2 LookTarget(Body body) {
    if (body.IsBodyLocal() && Util.IsInWoundView() && !WoundView.view.body.IsBodyLocal())
        return WoundView.view.body.transform.position;
    return body.targetLookPos;
}

public ClientToServer_NetBodySyncPacket(NetBody pb) {

WritePiggyback(pb);

var body = pb.body;
standing = body.standing && !is_piggyback;
climbing = standing && body.currentClimbable != null;
facing = body.isRight ? (byte)1 : (byte)2;

pos = pb.GetPosition();
targetLookPos = LookTarget(body);

if (body.conscious) {
moveDir = body.moveDir;
} else {
moveDir = Vector2.zero;
}
crouching = body.crouching;
offHand = body.handSlot != 0;

velocity = body.GetVelocity();

Session = pb.plr.BasePlayer.PoseSession.Value;
Sequence = unchecked(++ClientMain.PoseSequence);
Actor = pb.netId;
ActorVersion = pb.syncBody.Version;
}



public void Apply(NetBody nb) {
var body = nb.body;

bool alreadyCarried = nb.piggybacking_on != null;
{
// a packet still in flight from the ground must not stand them up or clear the carry
if (!alreadyCarried) {
// a legless body can never stand: vanilla re-ragdolls it every frame, so
// treat standing packets as lying and keep it down instead of thrashing.
bool wantStand = this.standing && body.hasLegs;
if (wantStand) {
is_piggyback = false;
body.shock = 0; // ensure that he will not get ragdolled later imidietly
if (FacingRight is bool right)
body.ForceSwitchDir(right);
} else {
body.shock = 100;
}
if (body.standing != wantStand) {
if (wantStand) {
body.ForceStand(); // force Stand
} else {
body.Ragdoll(); //ragdoll is guranteed to work
}
}
}
}


if (Net.IsClient) {
if (is_piggyback) {
if (NetBody.TryGetNetBodyFromId(piggyback, out var target_nb) && target_nb != nb) {
nb.StartPiggyback(target_nb, false, true);
}
} else if (nb.piggybacking_on != null && Util.IsWorldGenerated()) {
#if DEBUG
if (log.verbose) log.l($"Stopping piggybacking");
#endif
nb.StopPiggyback();
}
} else {
if ((nb.piggybacking_on != null) != is_piggyback) {
if (nb.piggybacking_on != null) {
// the carried client keeps reporting the ground spot until the pickup arrives.
// interact range is 9 and the server accepts up to 1.75x that, so 5 was inside a normal pickup.
bool fresh = Time.unscaledTime - nb.piggybackStartedUnscaled < 2f;
if (!is_piggyback && !fresh && !KM.DistanceCheck(this.pos, nb.piggybacking_on.pos, 18f)) {
if (log.verbose) log.warn($"{nb} is piggybacking but pos is too far, missed unpiggyback request?");// it does happen
nb.StopPiggyback();
}
}
}
WritePiggyback(nb);
}

if (nb.piggybacking_on == null) {
nb.SetBodyPosition(this.pos);

if (body.IsBodyLocal() && body.alive) {
ConsoleScript.instance.noClipPos = this.pos;
//consoleScript.instance.freecamPos = pack.pos;
if (Util.IsGeneratingWorld() && !Con._DEV_FREECAM) {
PlayerCamera.main.transform.position = body.transform.position;
}
}
}

body.targetLookPos = this.targetLookPos;
body.crouching = this.crouching;
if (nb.poseWindow.AllowHand(offHand == (body.handSlot != 0), Time.realtimeSinceStartupAsDouble)) {
    body.handSlot = offHand ? 1 : 0;
}

nb.moveDir = compressedmoveDir;
if (body.conscious) {
body.moveDir = moveDir;
}

Vector2 targetvel = (Vector2)this.velocity;

// setVelocity writes every limb. doing that while carried cancels the ragdoll flop and yanks them off the chest.
if (nb.piggybacking_on == null) {
if (body.standing) {
body.rb.velocity = targetvel;
} else {
body.SetVelocity(targetvel);
}
}

// fix the randomass jitter when on a rope
if (body.currentClimbable != null && !body.grounded) {
var gi = body.currentClimbable.GetGrabInfo(body.transform.position);
if (gi.distanceToPlayer < 1) {
var gggggggggggggggggggggg = targetvel.y * 0.1f;
var neeeeeeeeeeeee = body.climbableProgress + gggggggggggggggggggggg;
// idk why im doing this, i thought i could maybe make the rope jitter less noticable but idk if everything here is necessary
if (neeeeeeeeeeeee >= body.currentClimbable.totalLength) {
body.climbableProgress = body.currentClimbable.totalLength - 0.0001f;
body.climbVelocity = 0f;
} else if (neeeeeeeeeeeee <= 0f) {
body.climbVelocity = 0f;
} else {
body.climbVelocity = targetvel.y;
body.climbableProgress = gi.pathDistance;
}
} else if (gi.distanceToPlayer > 2) {
body.StopClimbing();
}
}

if (!body.IsBodyLocal() && body.sleeping && body.moveDir != Vector2.zero) { // if theyre sleeping and moving, they probably woke up
body.sleeping = false;
}


}

}
