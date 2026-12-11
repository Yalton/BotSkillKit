# BotSkillKit (Godot C# addon)

Tunable competence for AI opponents in Godot 4 / C#: six independent skill axes
that scale a bot down from full ability, plus the aim-drift, trigger-discipline
and stall-detection models the axes drive.

Dependency-free, and Godot-free in fact — **not one file in this module has a
single `using` statement.**

## Files

| File | Role |
|------|------|
| `BotSkillTuning.cs` | Six skill axes and the ~26 knob curves they drive. |
| `AimDriftModel.cs` | Wandering aim offset — a shaky hand, not a broken turret. |
| `BurstGate.cs` | Trigger discipline: the on/off duty cycle a nervous bot fires in. |
| `BotCombatPolicy.cs` | Grenade, parry, dodge, acquisition and projectile-evasion decisions. |
| `StepProgressMonitor.cs` | Detects a bot that is pathing but not actually getting anywhere. |
| `KitLive.cs` | Prints the `[BotSkillKit] live` marker once per process. |

No `Log.cs`: the only output is the one-time liveness marker.

## Install

```bash
git submodule add git@repo.billbert.co:artifactory/BotSkillKit.git addons/BotSkillKit
```

Submodule only: do not copy or edit the kit's files. If you already committed the
folder inline, `git rm -r --cached addons/BotSkillKit` first; `git submodule add`
refuses a path that is already in the index.

## Wiring

No autoload and no setup step. Give each bot a `BotSkillTuning` and the models it
drives, and tick them from the bot's frame loop:

```csharp
using Godot;
using BotSkillKit;

public partial class Bot : Node
{
    private readonly BotSkillTuning _tuning = new(aim: 0.4f, parry: 0.5f, dodge: 0.5f,
                                                  grenade: 0.3f, positioning: 0.6f, awareness: 0.5f);
    private readonly AimDriftModel _drift = new();   // first kit object prints "[BotSkillKit] live"
    private readonly BurstGate _burst = new();
    private readonly RandomNumberGenerator _rng = new();

    public override void _PhysicsProcess(double delta)
    {
        float aimOffsetDeg = _drift.Tick(delta, _tuning.AimDriftDeg, _tuning.AimDriftRetargetSec, _rng.Randf());
        bool holdTrigger = _burst.Tick(delta, _tuning.BurstOnSec, _tuning.BurstOffSec);
        if (holdTrigger) GD.Print($"firing, aim off by {aimOffsetDeg:0.0} degrees");
    }
}
```

Running the game prints `[BotSkillKit] live` once, when the first kit object is
created. The kit has no Godot dependency, so it writes the marker with
`System.Console.WriteLine`, which lands on the same stdout as `GD.Print`.

## The idea

**Six independent axes, not one difficulty dial.** Aim, Parry, Dodge, Grenade,
Positioning, Awareness. Practice is not a single skill: drilling your dodging
wants an opponent with lethal aim that never moves, and no monotonic scalar can
express that combination.

**The contract is that 1.0 is a no-op.** At full skill every handicap knob is off,
so `BotSkillTuning.Elite` behaves exactly like an untuned bot — difficulty scales
*downward* from full competence rather than upward from nothing. That means
adding this to an existing bot cannot change how it currently plays, which is what
makes it safe to adopt.

Two documented exceptions *add* capability at 1.0 rather than restoring it:
`TargetLeadFraction` (the source's bots never led moving targets, only bullet
drop) and the `ProjectileDodge*` knobs (they never evaded gunfire at all). Elite
is therefore strictly better than the original bot, not equal to it.

## API

```csharp
using BotSkillKit;

// One profile per bot. Six required parameters, no defaults — see below.
var tuning = new BotSkillTuning(aim: 0.4f, parry: 0.2f, dodge: 0.3f,
                                grenade: 0.5f, positioning: 0.6f, awareness: 0.8f);

// Or full competence.
var elite = BotSkillTuning.Elite;

// Per-axis edits, so a live console override cannot transpose two axes.
tuning = tuning.WithAim(0.9f);

// Per frame, driving the models from the knobs.
float aimOffsetDeg = _drift.Tick(delta, tuning.AimDriftDeg, tuning.AimDriftRetargetSec, rng.Randf());
bool holdTrigger  = _burst.Tick(delta, tuning.BurstOnSec, tuning.BurstOffSec);

// On opening an engagement.
_burst.PrimeFiring(tuning.BurstOnSec);

// Navigation, once per step.
switch (_monitor.Tick(pathIndex, cellX, cellY, distToWaypointPx, wantsToMove, dt))
{
    case StallVerdict.Nudge:   TryHop(); break;
    case StallVerdict.Abandon: DropPathAndEscapeLaterally(); break;
}
```

## Design notes

Almost all of this is preserved reasoning from the source, which had already
learned it the hard way. The comments in the files are worth reading before
changing any of it.

**Aim drifts; it does not jitter.** A bot holds the trigger continuously, so a
fresh random angle per shot reads as a malfunctioning turret. The offset eases
toward a slowly-rechosen destination instead, which reads as a shaky hand.

**Dropping drift to zero snaps back immediately.** The original returned early on
zero drift and left the retarget timer frozen, so raising the axis again eased
toward a *stale* destination chosen under the previous setting for up to a full
interval. Only reachable through a live console — but it made live tuning lie.

**A burst gate must be primed when an engagement opens.** A gate at its defaults
flips straight to the off phase on its first tick, so a low-skill bot's first
engagement was silent for up to a full off-period *on top of* its intended
hesitation. In playtest that read as the bot not having noticed you.

**The stall clock does not reset on a repeated identical step.** A replan handing
back the same step at the same index *is* the livelock — resetting there defeats
the guard entirely. The source calls this the identity rule and says "do not fix
this"; the demo asserts it.

**Six required constructor parameters, no defaults.** A defaulted axis is the same
hazard as a defaulted probability: every existing call site keeps compiling and
silently acquires whatever the default happened to be. Making them required forces
each one to be read.

## Porting caveats

Coupling-cut of `sundering/Scripts/Gameplay/Ai/` (2,587 lines, 10 files).

This is the **smallest edit of any extraction in the library**. Five of the ten
files had no `using` statements at all, so they moved across with the namespace
changed and nothing else. Whoever wrote them had already done the work of keeping
the decisions separate from the engine.

- **`AiBrain` (1,276 lines) was left behind.** It is the bot controller — movement,
  pathing execution, weapon handling, target tracking — and names the game's
  player, combat and navigation types throughout. This module is the competence
  model it consulted.
- **`ManeuverExecutor` (263 lines) was left behind.** Turning a decision into
  movement is engine work.
- **`BotShopPlanner` and `BotPerfReporter` were left behind.** Shopping is that
  game's economy; the reporter writes performance telemetry.
- **`BotNameGenerator` was left behind.** Twenty-seven lines, and the only one of
  the ten that imports Godot. A name list is not worth a dependency.
- **Comment references to non-shipped types were neutralised** — mentions of the
  bot controller, the reach helpers, the original test class and a debug console
  command. The reasoning they carried is intact; only the names that would dangle
  are gone.
- **Nothing else changed.** No renames, no signature changes, no restructuring.
  The knob curves, the clamps, the identity rule and the priming behaviour are
  byte-for-byte what shipped.

**Not included:** the source's own unit tests, which live in its test project. The
48 assertions in `BotSkillKit.demo` cover the same ground — the 1.0-is-a-no-op
contract on every axis, the two documented exceptions, monotonicity, the drift
snap-back, gate priming, and the stall identity rule.

## Provenance

Extracted from `sundering/Scripts/Gameplay/Ai/`, catalogued as part of C1 and
flagged there as the more reusable half of that row: *"a bot player rather than an
enemy AI — different system, arguably more reusable, since human-like bots with
tunable skill are hard and you have already solved it."* That held up. The
extraction cost was almost nothing because the source was already written as if it
would be extracted.
