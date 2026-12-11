namespace BotSkillKit;

/// <summary>
/// The bot's wandering aim offset, in degrees. Godot-free, so it is testable off-engine. In the
/// source project this was timer and easing maths embedded in the bot controller with no test
/// coverage at all.
///
/// WHY IT DRIFTS RATHER THAN JITTERS: the bot holds FireHeld continuously, so a fresh random angle
/// per shot reads as a malfunctioning turret rather than a person aiming badly. The offset eases
/// toward a slowly-rechosen destination instead, which reads as a shaky hand.
/// </summary>
public sealed class AimDriftModel
{
    /// <summary>Creates the model. The first kit object in a process prints the liveness marker.</summary>
    public AimDriftModel() => KitLive.Announce();

    private float _currentDeg;
    private float _targetDeg;
    private float _timer;

    /// <summary>Current offset in degrees. 0 means dead-on.</summary>
    public float CurrentDeg => _currentDeg;

    /// <summary>
    /// Advance one tick. <paramref name="driftDeg"/> is the half-width of the wander (0 disables it
    /// entirely), <paramref name="retargetSec"/> how often a new destination is chosen, and
    /// <paramref name="roll01"/> a 0..1 sample consumed only on the ticks that retarget.
    /// </summary>
    public float Tick(double delta, float driftDeg, float retargetSec, float roll01)
    {
        if (driftDeg <= 0f)
        {
            // Full skill: dead-on. The timer is reset too, unlike the original inline version, which
            // returned early and left it frozen — so lowering the axis live (for example from a debug console) used
            // to ease toward a STALE destination chosen under the previous setting for up to a full
            // retarget interval. Only reachable through the console, but it made live tuning lie.
            _currentDeg = 0f;
            _targetDeg = 0f;
            _timer = 0f;
            return 0f;
        }

        _timer -= (float)delta;
        if (_timer <= 0f)
        {
            _timer = retargetSec;
            float roll = roll01 < 0f ? 0f : (roll01 > 1f ? 1f : roll01);
            _targetDeg = (roll * 2f - 1f) * driftDeg;   // 0..1 sample -> [-driftDeg, +driftDeg]
        }

        // Ease a fraction of the way each tick, scaled so the offset arrives roughly as the timer
        // expires. Guard the divide: a zero retarget interval would produce NaN and freeze the aim.
        float k = retargetSec <= 0.0001f ? 1f : Clamp01((float)delta / retargetSec);
        _currentDeg += (_targetDeg - _currentDeg) * k;
        return _currentDeg;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
}
