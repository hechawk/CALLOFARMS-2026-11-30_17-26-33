using Unity.Netcode;
using UnityEngine;

// Shoots the player's own hand off on a stretching arm. As a punch it's steered with the mouse while the camera follows it, and hits whatever it reaches.
// As a grab it flies straight, brings back the first enemy and holds them until they're thrown.
// While it's out, either click on that hand calls it back. The cooldown starts when it's back.
[CreateAssetMenu(menuName = "Game/Effects/Stretch Arm")]
public class StretchArmEffect : PowerEffect
{
    [Tooltip("A network prefab with a StretchFist")]
    public NetworkObject prefab;
    public bool grab;

    [Header("Reach, for a player of normal size")]
    [Tooltip("Without charge. Only used with the Charge trigger.")]
    public float shortRange = 3.5f;
    public float range = 25f;
    public float speed = 18f;
    public float returnSpeed = 45f;
    [Tooltip("Higher = easier to hit with")]
    public float radius = 0.22f;
    [Tooltip("The fastest the mouse can turn it, in degrees per second. 0 = flies straight.")]
    public float steering = 400f;
    [Tooltip("With less charge than this the camera stays in first person")]
    [Range(0f, 1f)] public float followCharge = 0.3f;
    [Tooltip("Damage from enemies that makes the arm snap back")]
    public float health = 15f;
    [Tooltip("Speed the arm comes back at with someone in its hand")]
    public float dragSpeed = 20f;

    [Header("Punch: without charge, and fully charged")]
    public float weakDamage = 15f;
    public float fullDamage = 35f;
    public float weakKnock = 4f;
    public float fullKnock = 13f;

    [Header("Grab")]
    [Tooltip("How far in front of the player they're held")]
    public float holdDistance = 1.9f;
    public float holdTime = 2f;
    public float throwSpeed = 16f;
    [Tooltip("How much it wears down a shield that blocks it")]
    public float shieldDamage = 10f;

    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net.Fists[ctx.hand] != null) { ctx.cancelled = true; return; }
        StretchFist other = ctx.net.Fists[1 - ctx.hand];
        if (!grab && other != null && other.IsSteered) { ctx.cancelled = true; return; }
        ctx.cooldownLater = true;

        // From beside the head, unless there's a wall
        float size = ctx.UserSize;
        Vector3 from = ctx.origin, side = Vector3.Cross(Vector3.up, ctx.aim).normalized * (ctx.hand == 0 ? -0.3f : 0.3f);
        Vector3 to = (side + Vector3.down * 0.25f + ctx.aim * 0.4f) * size;
        if (!PlaceObjectEffect.TryHit(from, to.normalized, to.magnitude + radius * size, out _)) from += to;

        NetworkObject fist = Instantiate(prefab, from, Quaternion.LookRotation(ctx.aim));
        fist.GetComponent<StretchFist>().ServerLaunch(this, ctx);
    }
}
