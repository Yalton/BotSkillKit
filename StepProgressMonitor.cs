namespace BotSkillKit;

/// <summary>What the executor should do about the current step.</summary>
public enum StallVerdict
{
    /// <summary>Making headway (or too early to tell) — keep performing the step.</summary>
    None,
    /// <summary>No headway for a moment. Try a cheap physical escape (a hop clears a lip or a
    /// one-cell lump that autostep didn't take).</summary>
    Nudge,
    /// <summary>The nudge didn't help either. Give up on this path — drop it and let the caller
    /// escape laterally so the replan runs from somewhere the bot can actually leave.</summary>
    Abandon,
}

/// <summary>
/// Measures whether the bot is ACTUALLY closing on the current waypoint, and escalates when it is
/// not. Godot-free so it lives in the fast unit tier (same rationale as the reach helpers and
/// BotCombatPolicy): distances arrive as floats, time as a delta in seconds.
///
/// Why this exists (2026-07-25 playtest): the executor measured progress only inside its JUMP
/// branch, so a Walk step the bot could not physically enter pinned the path index forever — the
/// waypoint advance requires reaching the waypoint's COLUMN — and the bot stood pressed against the
/// obstruction with its move axis asserted for 26 seconds. The recurring lesson in this navigation
/// stack is that nothing gives up unless something measures progress, so the measurement belongs in
/// one shared place rather than one branch of one edge type.
///
/// IDENTITY RULE (learned from the jump livelock breaker, do not "fix" this): the stall clock is
/// keyed on (path index, cell) and deliberately does NOT reset when a replan hands back the same
/// step at the same index. That case IS the livelock — resetting there defeats the guard entirely.
/// </summary>
public sealed class StepProgressMonitor
{
    /// <summary>Creates the model. The first kit object in a process prints the liveness marker.</summary>
    public StepProgressMonitor() => KitLive.Announce();

    /// <summary>Seconds of no headway before the cheap escape (a hop).</summary>
    public float NudgeAfterSec { get; set; } = 0.6f;

    /// <summary>Seconds of no headway before the path is dropped. Must exceed NudgeAfterSec by
    /// enough for the hop to actually land and register progress.</summary>
    public float AbandonAfterSec { get; set; } = 1.6f;

    /// <summary>How much closer the bot must get for it to count as headway. Roughly a fifth of a
    /// 40px cell: smaller than a real step, larger than physics jitter against a wall.</summary>
    public float ProgressEpsilonPx { get; set; } = 8f;

    private int _pathIdx = -1;
    private int _cellX, _cellY;
    private float _bestDistPx = float.MaxValue;
    private float _stalledSec;
    private bool _nudged;

    /// <summary>
    /// Call once per executor tick for the step currently being performed.
    /// <paramref name="wantsToMove"/> must be false whenever the executor is deliberately holding
    /// still (lining up, mid-flight with no input) — standing still on purpose is not a stall.
    /// </summary>
    public StallVerdict Tick(int pathIdx, int cellX, int cellY, float distToWaypointPx, bool wantsToMove, float dt)
    {
        if (pathIdx != _pathIdx || cellX != _cellX || cellY != _cellY)
        {
            _pathIdx = pathIdx; _cellX = cellX; _cellY = cellY;
            _bestDistPx = distToWaypointPx;
            _stalledSec = 0f;
            _nudged = false;
            return StallVerdict.None;
        }

        // Real headway: got MEANINGFULLY closer than at any point on this step. Only this restarts
        // the clock — matching _updateTargetProgress's best-distance rule, so a bot rocking back and
        // forth against a wall cannot keep resetting itself.
        if (distToWaypointPx < _bestDistPx - ProgressEpsilonPx)
        {
            _bestDistPx = distToWaypointPx;
            _stalledSec = 0f;
            _nudged = false;
            return StallVerdict.None;
        }

        if (wantsToMove == false) return StallVerdict.None;

        _stalledSec += dt;

        if (_stalledSec >= AbandonAfterSec)
        {
            // Re-arm rather than latch: the caller drops the path here, and re-reporting every tick
            // would spam InvalidatePath and never let a fresh plan land.
            _stalledSec = 0f;
            _nudged = false;
            _bestDistPx = distToWaypointPx;
            return StallVerdict.Abandon;
        }

        if (_nudged == false && _stalledSec >= NudgeAfterSec)
        {
            _nudged = true;
            return StallVerdict.Nudge;
        }

        return StallVerdict.None;
    }

    /// <summary>Forget the current step entirely (path cleared, target changed).</summary>
    public void Reset()
    {
        _pathIdx = -1;
        _bestDistPx = float.MaxValue;
        _stalledSec = 0f;
        _nudged = false;
    }
}
