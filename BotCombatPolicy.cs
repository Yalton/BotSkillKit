namespace BotSkillKit;

/// <summary>
/// Pure decision math for the bot's grenade and active-ability use. Deliberately Godot-free so it
/// lives in the fast unit tier (same rationale as the reach helpers): distances arrive as floats, time as a
/// double seconds clock, randomness as an injected 0..1 roll. the bot controller is the only caller and does
/// all the perception; this class attempts actions and commits side effects on success.
/// </summary>
public sealed class BotCombatPolicy
{
    /// <summary>Creates the model. The first kit object in a process prints the liveness marker.</summary>
    public BotCombatPolicy() => KitLive.Announce();

    // Grenade gating. The minimum is the SELF-DAMAGE GUARD: Frag's blast Radius is 300px, so a bot
    // throwing closer than that splashes itself. Same class of bug as the ranged enemy that shot
    // itself to death (PR #47) — a combat actor that ignores its own blast is not a corner case here.
    /// <summary>Minimum throw distance in pixels. Settable to tune difficulty.</summary>
    public float GrenadeMinThrowPx { get; set; } = 420f;   // 300 blast + 120 margin

    /// <summary>Maximum throw distance in pixels. Settable to tune difficulty.</summary>
    public float GrenadeMaxThrowPx { get; set; } = 1400f;

    /// <summary>Cooldown between grenade throws in seconds. Settable to tune difficulty.</summary>
    public float GrenadeCooldownSec { get; set; } = 3.0f;

    private double _nextGrenadeAt = double.NegativeInfinity;

    /// <summary>
    /// Attempt to throw a grenade. On true return, commits the cooldown — must not be called
    /// speculatively (e.g., scoring multiple candidate actions before picking one) or the cooldown
    /// will be wasted and the bot never throws again during that window.
    /// </summary>
    public bool TryThrowGrenade(float distPx, bool hasLos, bool hasGrenade, int budgetRemaining, double now)
    {
        if (hasGrenade == false) return false;
        if (budgetRemaining <= 0) return false;
        if (hasLos == false) return false;
        if (distPx < GrenadeMinThrowPx || distPx > GrenadeMaxThrowPx) return false;
        if (now < _nextGrenadeAt) return false;

        _nextGrenadeAt = now + GrenadeCooldownSec;
        return true;
    }

    // Parry reaction. This is the difficulty dial: a bot that parries the instant a projectile
    // exists is unbeatable at range, because every shot you take comes straight back. The delay
    // makes it miss fast/close shots the way a human does.
    public float ParryReactionMinSec { get; set; } = 0.12f;
    public float ParryReactionMaxSec { get; set; } = 0.25f;

    /// <summary>Chance (0..1) to skip a parry attempt entirely. The competence knob: a low-skill bot
    /// does not merely react slowly, it frequently fails to react at all. Rolled ONCE per reaction
    /// scheduled, not per tick — rolling per tick would make any non-zero chance certain within a
    /// few frames, which is the same "fires every tick" trap the nav backoff hit twice.</summary>
    public float ParryWhiffChance { get; set; } = 0f;

    private double _parryFireAt = double.NaN;
    private bool _parryWhiffed;

    /// <summary>
    /// Call once per decision tick. Returns true on the single tick the bot should press its
    /// ability. `reactionRoll01` is a 0..1 sample used only when a new reaction is scheduled;
    /// `whiffRoll01` is sampled at the same moment and decides whether this reaction happens at all.
    /// <para>
    /// The whiff roll DEFAULTS TO 1f, which never whiffs (`1f &lt; chance` is false for any chance
    /// &lt;= 1). Defaulting it to 0 would make every caller that omits it whiff at ANY non-zero
    /// chance — a silent behaviour inversion of exactly the kind this codebase keeps getting
    /// bitten by.
    /// </para>
    /// </summary>
    public bool TickParry(double now, bool threatInbound, bool abilityReady,
                          float reactionRoll01, float whiffRoll01 = 1f)
    {
        if (abilityReady == false)
        {
            _parryFireAt = double.NaN;   // cooldown -> forget any pending reaction
            _parryWhiffed = false;
            return false;
        }

        if (double.IsNaN(_parryFireAt))
        {
            if (threatInbound == false) { _parryWhiffed = false; return false; }
            float roll = reactionRoll01 < 0f ? 0f : (reactionRoll01 > 1f ? 1f : reactionRoll01);
            // Same clamp as `roll` above: whiffRoll01 is conceptually identical, a 0..1 sample,
            // and an out-of-range caller value must not silently invert the whiff comparison.
            float whiffRoll = whiffRoll01 < 0f ? 0f : (whiffRoll01 > 1f ? 1f : whiffRoll01);
            _parryWhiffed = whiffRoll < ParryWhiffChance;
            _parryFireAt = now + ParryReactionMinSec + roll * (ParryReactionMaxSec - ParryReactionMinSec);
            return false;
        }

        if (now < _parryFireAt) return false;

        // Reaction elapsed. RE-VERIFY: the shot may have already passed, hit terrain, or been
        // dodged, and parrying at thin air both wastes the cooldown and looks broken.
        _parryFireAt = double.NaN;
        if (_parryWhiffed) { _parryWhiffed = false; return false; }
        return threatInbound;
    }

    // ── Blast dodge ────────────────────────────────────────────────────────────────────────────

    // 2026-07-25 playtest: bots parried grenades well, but a grenade they failed to parry was simply
    // ignored — they stood on top of it and ate the blast. This is the "get away from it" half.

    /// <summary>Clearance the bot wants beyond the blast radius before it stops fleeing.</summary>
    public float DodgeMarginPx { get; set; } = 160f;

    /// <summary>
    /// How long a dodge stays committed once started. This is not a feel knob so much as a
    /// correctness one: a grenade's sim is freed the instant it detonates while the blast still
    /// lands, and re-deciding every tick lets a bot flip-flop across a grenade and never leave.
    /// NOT a difficulty axis — see the spec's Non-negotiables.
    /// </summary>
    public float DodgeCommitSec { get; set; } = 0.55f;

    /// <summary>Delay between spotting a blast threat and starting to run. The honest low-skill
    /// failure: the grenade detonates before the bot moves.</summary>
    public float DodgeReactionSec { get; set; } = 0f;

    /// <summary>Chance (0..1) to ignore a blast threat outright. Rolled once per fresh threat —
    /// where "fresh" means a DIFFERENT threat id, not merely a gap in threatKnown.
    ///
    /// The identity gap this used to carry (documented as a known limitation on 2026-07-26, closed
    /// the same day): with no threat id, a rolled ignore covered every threat that stayed
    /// continuously known. A second grenade landing while the first was still live never cleared
    /// threatKnown, so the original decision carried over without a re-roll and the effective
    /// "ignore episode" was bounded by how long ANY threat stayed known rather than by one
    /// grenade's lifetime. Under sustained pressure that read as the bot giving up on grenades for
    /// several seconds instead of missing one. ProjectileSimState.Id is server-assigned and stable,
    /// so TryFindNearestBlastThreat now hands it over and each grenade gets its own decision.</summary>
    public float DodgeIgnoreChance { get; set; } = 0f;

    private double _dodgeUntil = double.NegativeInfinity;
    private int _dodgeDir;
    private double _dodgeReactAt = double.NaN;   // NaN = no threat currently being reacted to
    private bool _dodgeIgnored;
    private ulong _dodgeThreatId;                // which threat the reaction/ignore state belongs to

    /// <summary>
    /// Call once per decision tick with the nearest known blast threat. Returns true while the bot
    /// should be running away, with <paramref name="dodgeDir"/> the horizontal direction to run.
    /// <paramref name="awayDir"/> is the caller's "which way is away" (sign of self.X - threat.X);
    /// a zero — the bot standing dead on top of the grenade — resolves to a real direction rather
    /// than to "stand still". <paramref name="ignoreRoll01"/> is sampled once per fresh threat.
    /// </summary>
    public bool TickDodge(double now, bool threatKnown, ulong threatId, float distPx,
                          float blastRadiusPx, int awayDir, float ignoreRoll01, out int dodgeDir)
    {
        bool inRange = threatKnown && distPx <= blastRadiusPx + DodgeMarginPx;

        // The reaction/ignore state resets on `threatKnown == false` (genuinely no threat), NOT on
        // `inRange == false`. A threat's distance can oscillate across the blastRadius+margin
        // boundary while it is the SAME threat the whole time (still threatKnown); gating the
        // reset on mere range exit meant every brief re-entry paid a fresh DodgeReactionSec delay,
        // and the existing DodgeCommitSec window could lapse during that wait -- the bot stopped
        // fleeing a grenade that never actually left. DodgeCommitSec exists to prevent exactly this
        // kind of flip-flop; resetting on range alone reintroduced it through a different door.
        if (threatKnown)
        {
            // Fresh threat: start the reaction clock and roll whether we bother at all. "Fresh" is
            // a CHANGE OF ID as well as a first sighting — a different grenade becoming the nearest
            // one is a new decision, not a continuation of the last.
            if (double.IsNaN(_dodgeReactAt) || threatId != _dodgeThreatId)
            {
                _dodgeThreatId = threatId;
                _dodgeReactAt = now + DodgeReactionSec;
                // Same clamp as TickParry's roll: an out-of-range caller value must not silently
                // invert the ignore comparison.
                float ignoreRoll = ignoreRoll01 < 0f ? 0f : (ignoreRoll01 > 1f ? 1f : ignoreRoll01);
                // `>= 1f` arm: see the identical guard in TickProjectileDodge. A closed-[0,1] clamp
                // lets a roll of exactly 1.0 slip past `roll < 1.0`. Behaviour-identical for every
                // value DodgeIgnoreChance's curve actually produces (it tops out at 0.9); this
                // keeps the two dodges from disagreeing at an endpoint one of them might reach.
                _dodgeIgnored = DodgeIgnoreChance >= 1f || ignoreRoll < DodgeIgnoreChance;
            }

            // Only actually commit to fleeing while genuinely in range -- a threat that is known
            // but currently out of range shouldn't start (or refresh) a fresh escape, but per the
            // comment above it also must not lose its reaction/ignore state while it waits.
            if (inRange && _dodgeIgnored == false && now >= _dodgeReactAt)
            {
                // Refresh the commit, but keep the direction already chosen if one is live —
                // reversing mid-escape is how a bot ends up oscillating beside the thing it flees.
                if (now >= _dodgeUntil)
                    _dodgeDir = awayDir != 0 ? (awayDir > 0 ? 1 : -1) : 1;
                _dodgeUntil = now + DodgeCommitSec;
            }
        }
        else
        {
            _dodgeReactAt = double.NaN;   // threat gone -> next one gets a fresh reaction + roll
            _dodgeIgnored = false;
            _dodgeThreatId = 0;
        }

        if (now < _dodgeUntil)
        {
            dodgeDir = _dodgeDir;
            return true;
        }

        dodgeDir = 0;
        return false;
    }

    // ── Target acquisition / Awareness (2026-07-26) ────────────────────────────────────────────
    // Before this, bots noticed a hostile on the exact tick it entered AggroRadius, every time,
    // with no chance of overlooking it. That is the one thing no human opponent does.

    /// <summary>How long a newly-seen candidate goes unnoticed. 0 restores instant acquisition.</summary>
    public float TargetAcquireDelaySec { get; set; } = 0f;

    /// <summary>Chance to overlook a candidate outright, rolled once per fresh candidate.</summary>
    public float TargetOverlookChance { get; set; } = 0f;

    /// <summary>How long an overlooked candidate stays overlooked before the bot gets another look.
    /// A feel/correctness guard rather than a difficulty axis: without it an overlook roll would be
    /// re-taken every tick, so at any chance below 1 the bot notices within a few frames anyway and
    /// the knob does nothing. NOT driven by the Awareness axis.</summary>
    public float TargetOverlookCooldownSec { get; set; } = 2.0f;

    // Keyed by candidate ID, unlike the dodge state above. TickDodge's documented weakness is that
    // it has no threat identity, so a decision taken about one grenade silently applies to the next;
    // acquisition gets an id because the caller already has one for free, and repeating that gap
    // knowingly would be worse than inheriting it.
    private ulong _awareCandidateId;
    private double _awareNoticeAt;
    private bool _awareOverlooked;
    private double _awareOverlookUntil;

    /// <summary>
    /// Call once per tick with the candidate the bot WOULD engage. Returns true when it has actually
    /// noticed that candidate and may act on it. <paramref name="candidateId"/> is any stable
    /// non-zero id for the candidate (a stable instance id at the call site); 0 means "nothing in
    /// range". Widened to ulong so an instance id cannot alias by truncating into an int. <paramref name="overlookRoll01"/>
    /// is sampled once per fresh candidate.
    ///
    /// Retaliation is deliberately NOT routed through here — see the bot controller. A bot that fails to notice
    /// the player currently shooting it is broken, not unaware.
    /// </summary>
    public bool TickTargetAcquisition(double now, ulong candidateId, float overlookRoll01)
    {
        if (candidateId == 0)
        {
            _awareCandidateId = 0;
            return false;
        }

        // A fresh candidate, OR the same one getting a second look after its overlook expired.
        bool isNew = candidateId != _awareCandidateId;
        bool overlookLapsed = _awareOverlooked && now >= _awareOverlookUntil;
        if (isNew || overlookLapsed)
        {
            _awareCandidateId = candidateId;
            _awareNoticeAt = now + TargetAcquireDelaySec;
            float roll = overlookRoll01 < 0f ? 0f : (overlookRoll01 > 1f ? 1f : overlookRoll01);
            // `>= 1f` arm for the closed-clamp endpoint, as in both dodges.
            _awareOverlooked = TargetOverlookChance >= 1f || roll < TargetOverlookChance;
            _awareOverlookUntil = _awareOverlooked ? now + TargetOverlookCooldownSec : double.NegativeInfinity;
        }

        if (_awareOverlooked) return false;
        return now >= _awareNoticeAt;
    }

    // ── Projectile dodge (2026-07-26) ──────────────────────────────────────────────────────────
    // Blast dodge above answers "a grenade is about to go off under me". This answers "a shot is
    // about to hit me", which is a different problem with a different geometry: a grenade is a point
    // you run away FROM, a bullet is a LINE you get out of. Running away from a bullet along its own
    // travel axis achieves nothing, which is why this decides an evasion MODE from the incoming
    // angle instead of reusing a flee direction.

    /// <summary>Delay between a shot becoming predictable and the bot reacting. Much shorter than
    /// DodgeReactionSec — a bullet resolves in a fraction of a grenade's fuse, so a reaction scaled
    /// for grenades would mean the shot has always landed by the time the bot moves. At low Dodge
    /// this is deliberately longer than most shots' flight time: the honest failure is that the bot
    /// simply gets hit.</summary>
    public float ProjectileDodgeReactionSec { get; set; } = 0.08f;

    /// <summary>Chance (0..1) to not react to an inbound shot at all. Note the endpoint at full
    /// skill is NOT zero — a bot that evades every shot it can see is not a difficult opponent, it
    /// is an unbeatable one, and the fight stops being winnable rather than getting harder.
    ///
    /// Carries the SAME threat-identity limitation as DodgeIgnoreChance above, for the same reason
    /// (the caller hands over one threat's geometry, not its id): a rolled ignore covers every shot
    /// that keeps `threatKnown` continuously true. Under sustained fire that reads as the bot
    /// ignoring a burst rather than one bullet. Fixing it is the same API change.</summary>
    public float ProjectileDodgeIgnoreChance { get; set; } = 0.15f;

    /// <summary>How long an evasion stays committed. A correctness guard like DodgeCommitSec, not a
    /// difficulty axis, and shorter than it: a bullet is past you or in you quickly, so a long
    /// commit would leave the bot mid-hop for shots that resolved a while ago.</summary>
    public float ProjectileDodgeCommitSec { get; set; } = 0.35f;

    /// <summary>Below this |normalised Y| the incoming shot counts as FLAT, and the evasion is
    /// vertical (a hop). Above it the shot is plunging, and the evasion is lateral. 0.5 is the
    /// 30°-from-horizontal line — a shot steeper than that is one a sidestep can actually clear.</summary>
    public const float FlatShotVerticality = 0.5f;

    private double _projDodgeUntil = double.NegativeInfinity;
    private double _projDodgeReactAt = double.NaN;   // NaN = no shot currently being reacted to
    private bool _projDodgeIgnored;
    private int _projDodgeDir;
    private bool _projDodgeJump;

    /// <summary>
    /// Call once per decision tick with the most imminent inbound shot. Returns true while the bot
    /// should be evading, with the horizontal drive and whether to hop.
    ///
    /// <paramref name="incomingVerticality"/> is |normalised velocity Y| of that shot: 0 is dead
    /// flat, 1 is straight down. <paramref name="lateralAwayDir"/> is the caller's preferred
    /// horizontal escape sign. <paramref name="lateralBlocked"/> is terrain's veto on that
    /// direction — today, a ledge the bot would otherwise run off.
    ///
    /// A blocked lateral zeroes the MOVEMENT but never cancels the JUMP. That asymmetry is the
    /// whole fix for the ledge bug: hopping in place still evades a flat shot, while it is the
    /// horizontal drive that carries the bot over the edge. Treating "blocked" as a reason to
    /// suppress the hop instead would trade a fall for a hit and lose the evasion as well.
    /// </summary>
    public bool TickProjectileDodge(double now, bool threatKnown, float incomingVerticality,
                                    int lateralAwayDir, bool lateralBlocked, float ignoreRoll01,
                                    out int moveDir, out bool jump)
    {
        if (threatKnown)
        {
            if (double.IsNaN(_projDodgeReactAt))
            {
                _projDodgeReactAt = now + ProjectileDodgeReactionSec;
                // Clamped like every other injected roll here: an out-of-range value must not
                // silently invert the comparison into "always ignore" (or "never").
                float roll = ignoreRoll01 < 0f ? 0f : (ignoreRoll01 > 1f ? 1f : ignoreRoll01);
                // The `>= 1f` arm is not redundant: with the roll clamped to a CLOSED [0,1], a roll
                // of exactly 1.0 escapes `roll < 1.0`, so a chance of 1.0 would mean "almost
                // always" rather than "always". No curve reaches 1.0 today, which is precisely why
                // this is worth pinning now — it is a trap laid for whoever authors the next one.
                _projDodgeIgnored = ProjectileDodgeIgnoreChance >= 1f || roll < ProjectileDodgeIgnoreChance;
            }

            if (_projDodgeIgnored == false && now >= _projDodgeReactAt)
            {
                // Latch the mode once per evasion, for the same reason the blast dodge latches its
                // direction: re-deciding every tick as the shot's angle changes is how a bot ends
                // up stuttering in place instead of committing to getting out of the way.
                if (now >= _projDodgeUntil)
                {
                    float vert = incomingVerticality < 0f ? -incomingVerticality : incomingVerticality;
                    _projDodgeJump = vert < FlatShotVerticality;
                    _projDodgeDir = lateralAwayDir > 0 ? 1 : (lateralAwayDir < 0 ? -1 : 0);
                }
                _projDodgeUntil = now + ProjectileDodgeCommitSec;
            }
        }
        else
        {
            _projDodgeReactAt = double.NaN;   // shot gone -> the next one gets a fresh reaction + roll
            _projDodgeIgnored = false;
        }

        if (now < _projDodgeUntil)
        {
            moveDir = lateralBlocked ? 0 : _projDodgeDir;
            jump = _projDodgeJump;
            return true;
        }

        moveDir = 0;
        jump = false;
        return false;
    }
}
