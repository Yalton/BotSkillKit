namespace BotSkillKit;

/// <summary>
/// Axis→knob curves for tunable bot combat competence. Godot-free, so the curve math is testable
/// off-engine.
///
/// Six INDEPENDENT axes rather than one difficulty dial: practice is not a single skill, and
/// drilling dodging wants an opponent with lethal aim that never moves — a combination no monotonic
/// scalar can express.
///
/// CONTRACT: at axis 1.0 every knob equals the constant the source game shipped with, so
/// <see cref="Elite"/> is a behavioural no-op and difficulty scales DOWNWARD from full
/// competence. The demo harness asserts it. TWO documented exceptions, both of which ADD
/// capability at 1.0 rather than restoring it, so Elite is strictly better than the original:
///   - TargetLeadFraction — bots never led moving targets, only bullet drop.
///   - ProjectileDodge*   — bots never evaded gunfire at all.
/// Awareness is deliberately NOT a third: both its knobs restore instant, unfailing acquisition at
/// 1.0, which is exactly what bots did before it existed.
/// </summary>
public readonly struct BotSkillTuning
{
    public float Aim { get; }
    public float Parry { get; }
    public float Dodge { get; }
    public float Grenade { get; }
    public float Positioning { get; }
    public float Awareness { get; }

    // Six required parameters, no defaults. A defaulted axis is the same hidden-default hazard as a
    // defaulted probability roll: every existing 5-arg call site would keep compiling and silently
    // acquire whatever the default happened to be. Making it required forces each one to be read.
    public BotSkillTuning(float aim, float parry, float dodge, float grenade, float positioning,
                          float awareness)
    {
        Aim = Clamp01(aim);
        Parry = Clamp01(parry);
        Dodge = Clamp01(dodge);
        Grenade = Clamp01(grenade);
        Positioning = Clamp01(positioning);
        Awareness = Clamp01(awareness);
        KitLive.Announce();
    }

    /// <summary>Today's behaviour — every axis maxed. The default for any bot with no profile.</summary>
    public static BotSkillTuning Elite => new(1f, 1f, 1f, 1f, 1f, 1f);

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    private static float Lerp(float at0, float at1, float t) => at0 + (at1 - at0) * t;

    // ── Aim ────────────────────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Aim replaced — the other four axes pass through unchanged.
    /// Named per-axis so a live console override (a per-axis setter) can never transpose two
    /// axes the way five positional constructor calls invited.</summary>
    public BotSkillTuning WithAim(float v) => new(v, Parry, Dodge, Grenade, Positioning, Awareness);

    /// <summary>Half-width of the wandering aim offset, in degrees. 0 at full skill.</summary>
    public float AimDriftDeg => Lerp(9f, 0f, Aim);

    /// <summary>How often the drift picks a new destination. Slower = longer spent badly aimed.</summary>
    public float AimDriftRetargetSec => Lerp(0.9f, 0.25f, Aim);

    /// <summary>Fraction of the ballistic drop compensation applied. Below 1 the shot falls short,
    /// and it falls short MORE at range — which is why accuracy degrades with distance for free.</summary>
    public float LeadFraction => Lerp(0.35f, 1f, Aim);

    /// <summary>Fraction of the target's velocity led. 0 today for everyone (new capability).</summary>
    public float TargetLeadFraction => Lerp(0f, 1f, Aim);

    /// <summary>Multiplier on FireRange — weak bots do not take long-range potshots.</summary>
    public float FireRangeScale => Lerp(0.45f, 1f, Aim);

    /// <summary>Hesitation between acquiring a target and opening fire.</summary>
    public float TriggerDelaySec => Lerp(0.5f, 0f, Aim);

    /// <summary>Burst length while firing.</summary>
    public float BurstOnSec => Lerp(0.35f, 2f, Aim);

    /// <summary>Pause between bursts. 0 at full skill = the continuous fire bots have today.</summary>
    public float BurstOffSec => Lerp(0.9f, 0f, Aim);

    // ── Parry ──────────────────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Parry replaced — see WithAim.</summary>
    public BotSkillTuning WithParry(float v) => new(Aim, v, Dodge, Grenade, Positioning, Awareness);

    /// <summary>How long the bot takes to notice and react to an inbound shot, sampled uniformly
    /// between Min and Max. 0.55-0.95s at 0 skill reads as a slow, late reaction; 0.12-0.25s at
    /// full skill is today's reflex-fast parry window.</summary>
    public float ParryReactionMinSec => Lerp(0.55f, 0.12f, Parry);
    public float ParryReactionMaxSec => Lerp(0.95f, 0.25f, Parry);

    /// <summary>Chance to skip a parry attempt entirely. At 0.75 the bot mostly does not react.</summary>
    public float ParryWhiffChance => Lerp(0.75f, 0f, Parry);

    // ── Dodge (blast only) ─────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Dodge replaced — see WithAim.</summary>
    public BotSkillTuning WithDodge(float v) => new(Aim, Parry, v, Grenade, Positioning, Awareness);

    /// <summary>Delay before a spotted blast threat starts the dodge. A slow reaction is the honest
    /// failure mode: the grenade simply detonates first.</summary>
    public float DodgeReactionSec => Lerp(1.2f, 0f, Dodge);

    public float DodgeIgnoreChance => Lerp(0.9f, 0f, Dodge);
    public float DodgeMarginPx => Lerp(40f, 160f, Dodge);

    // ── Dodge (projectiles) ────────────────────────────────────────────────────────────────────
    // SECOND DOCUMENTED EXCEPTION to the axis-1.0 contract, and a larger one than TargetLeadFraction:
    // bots did not evade gunfire AT ALL before this, so there is no "today's constant" to restore and
    // `elite` is now strictly better than a pre-branch bot rather than identical to one. Called out
    // here because §2's invariant is otherwise the first thing to check when elite feels different —
    // and from this change onward, it legitimately will.

    /// <summary>Reaction delay for an inbound SHOT, an order of magnitude tighter than the grenade
    /// reaction above because a bullet resolves in a fraction of a fuse. The low end is deliberately
    /// longer than most shots stay in flight, so a poor dodger does not "evade late" — it just gets
    /// hit, which is the honest failure.</summary>
    public float ProjectileDodgeReactionSec => Lerp(0.45f, 0.08f, Dodge);

    /// <summary>Chance to not react to a shot at all. NOTE THE ENDPOINT: 0.15 at full skill, not 0.
    /// A bot that evades every shot it can see is not a hard opponent, it is an unbeatable one —
    /// the fight stops being winnable instead of getting harder. Every other axis restores a
    /// constant at 1.0; this one keeps a floor on purpose.</summary>
    public float ProjectileDodgeIgnoreChance => Lerp(0.95f, 0.15f, Dodge);

    // ── Grenade ────────────────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Grenade replaced — see WithAim.</summary>
    public BotSkillTuning WithGrenade(float v) => new(Aim, Parry, Dodge, v, Positioning, Awareness);

    // How often the bot throws and how far it dares to — GrenadeMinThrowPx stays fixed (self-damage
    // guard, not a skill knob; see the Non-negotiables in the design spec).
    public float GrenadeCooldownSec => Lerp(9f, 3f, Grenade);
    public float GrenadeMaxThrowPx => Lerp(700f, 1400f, Grenade);

    // ── Positioning ────────────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Positioning replaced — see WithAim.</summary>
    public BotSkillTuning WithPositioning(float v) => new(Aim, Parry, Dodge, Grenade, v, Awareness);

    // At 0 the engage band is wide and sloppy (wanders too close AND too far) and the bot strafes
    // and hops rarely; at 1 it holds the current 700-1100px standoff.
    //
    // NOTE THE SUFFIX. These describe the POSITIONING AXIS ALONE, and the standoff they ask for can
    // sit outside what the AIM axis leaves the bot able to shoot: FireRangeScale pulls the weapon
    // range IN as aim drops while this pushes the band OUT as positioning drops, so two axes that
    // never reference each other meet inside a range comparison neither one can see. At the shipped
    // `recruit` (aim 0.15 / pos 0.20) that put the band's outer edge 222px BEYOND the weapon: the
    // bot closes to 1500px, decides it has arrived, and strafes there forever while
    // `dist <= _fireRange` stays false — it never fires unless the player walks into it.
    // Positioning a live bot MUST go through EngageMinPxFor/EngageMaxPxFor, which resolve the
    // coupling and restore the invariant the bot controller states in prose: "FireRange > EngageMax so it also
    // fires while closing."
    public float EngageMinPxUnclamped => Lerp(300f, 700f, Positioning);
    public float EngageMaxPxUnclamped => Lerp(1600f, 1100f, Positioning);

    public float StrafeLegMinSec => Lerp(1.6f, 0.45f, Positioning);
    public float StrafeLegMaxSec => Lerp(2.4f, 1.1f, Positioning);
    // #521 (owner ruling 2026-08-14: "they just should not bhop nearly as often, it's not needed").
    // The elite end was 0.9-2.4s, so a high-Positioning bot hopped every ~1-2s while engaging —
    // ON TOP of the reactive hops blast/projectile dodging already adds. That read as constant
    // bhopping in the 8-11 playtest. Now 3.5-7s: roughly a quarter as often.
    //
    // The ROUTINE hop is what was cut. Reactive dodging is untouched — it is a separate trigger, and
    // it is the half that actually does work (a hop that answers an incoming blast). What was not
    // needed was the metronomic hopping between threats.
    //
    // The skill curve still reads: an elite bot (3.5-7s) hops about 1.7x more often than a novice
    // (6-12s), it just no longer looks like a bunny-hop exploit. Keep this endpoint in sync with
    // the bot controller.EvasiveJumpMinSeconds/MaxSeconds — the no-profile defaults there are documented to
    // reproduce axis 1.0 exactly, and BotSkillRegistryHarness pins it.
    public float EvasiveJumpMinSec => Lerp(6f, 3.5f, Positioning);
    public float EvasiveJumpMaxSec => Lerp(12f, 7f, Positioning);

    // ── Aim ↔ Positioning coupling ─────────────────────────────────────────────────────────────
    /// <summary>How far inside the weapon's reach the engage band's outer edge must stay.
    /// Absolute rather than a fraction of the range on purpose: the quantity it models is how far
    /// a target drifts during a burst, which does not get larger because the bot's gun does.
    /// 200px also happens to leave `regular`, `veteran` and `elite` untouched, so the clamp acts
    /// only where the band was genuinely outside the weapon.</summary>
    public const float FireRangeHeadroomPx = 200f;

    /// <summary>Narrowest workable engage band. Below this, "too far → close in" and "too close →
    /// back off" overlap within one tick of movement and the bot oscillates in place.</summary>
    public const float MinEngageBandPx = 200f;

    /// <summary>Effective weapon range for this tuning. The base is passed in rather than mirrored
    /// here so the bot controller stays its single definition and no second constant can drift from it.</summary>
    public float FireRangePx(float baseFireRangePx) => baseFireRangePx * FireRangeScale;

    /// <summary>Engage-band outer edge, clamped so the bot can always shoot from inside its own
    /// standoff. The BAND yields to the weapon and never the reverse: a short fire range is the aim
    /// axis doing its job ("weak bots do not take long-range potshots"), so widening the range to
    /// fit the band would undo that axis instead of fixing the coupling between them.</summary>
    public float EngageMaxPxFor(float baseFireRangePx)
    {
        float cap = FireRangePx(baseFireRangePx) - FireRangeHeadroomPx;
        if (cap < MinEngageBandPx) cap = MinEngageBandPx;   // pathological base range; stay sane
        float band = EngageMaxPxUnclamped;
        return band < cap ? band : cap;
    }

    /// <summary>Engage-band inner edge, held at least MinEngageBandPx below the CLAMPED outer edge
    /// so pulling that edge in can never invert or collapse the band.</summary>
    public float EngageMinPxFor(float baseFireRangePx)
    {
        float ceiling = EngageMaxPxFor(baseFireRangePx) - MinEngageBandPx;
        if (ceiling < 0f) ceiling = 0f;
        float band = EngageMinPxUnclamped;
        return band < ceiling ? band : ceiling;
    }

    // ── Awareness ──────────────────────────────────────────────────────────────────────────────
    /// <summary>New tuning with ONLY Awareness replaced — see WithAim.</summary>
    public BotSkillTuning WithAwareness(float v) => new(Aim, Parry, Dodge, Grenade, Positioning, v);

    // A SIXTH axis rather than a fold into Aim, because noticing and shooting are genuinely separate
    // competences: "perfect marksmanship, takes a second to spot you" is a real and useful opponent,
    // and no scalar that conflates them can express it. Both knobs restore today's behaviour at 1.0
    // (instant, unfailing acquisition), so this axis does NOT widen the §2 exception list.

    /// <summary>How long a newly-visible hostile goes unnoticed before the bot will engage it.
    /// 0 at full skill — today's bots acquire on the very tick a target enters range.</summary>
    public float TargetAcquireDelaySec => Lerp(0.9f, 0f, Awareness);

    /// <summary>Chance to simply not register a candidate, re-rolled after
    /// BotCombatPolicy.TargetOverlookCooldownSec. 0 at full skill. This is what makes a low-awareness
    /// bot feel distractible rather than merely slow: the delay alone reads as uniform lag, while an
    /// outright miss reads as not having looked your way.</summary>
    public float TargetOverlookChance => Lerp(0.55f, 0f, Awareness);
}
