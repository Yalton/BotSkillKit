namespace BotSkillKit;

/// <summary>
/// Trigger discipline: the on/off duty cycle a low-skill bot fires in, rather than the continuous
/// stream a full-skill one holds. Godot-free. In the source project this was pure
/// maths sitting inside the bot controller with no test coverage.
/// </summary>
public sealed class BurstGate
{
    /// <summary>Creates the model. The first kit object in a process prints the liveness marker.</summary>
    public BurstGate() => KitLive.Announce();

    private bool _firing = true;
    private float _timer;

    /// <summary>Whether the trigger is currently allowed down.</summary>
    public bool IsFiring => _firing;

    /// <summary>
    /// Open a fresh engagement in the FIRING phase. Without this, a gate left at its defaults
    /// (_timer == 0) flips straight to the OFF phase on its first Tick, so a low-skill bot's first
    /// engagement was silent for up to offSec ON TOP of its intended trigger hesitation — a feel
    /// bug that read as the bot not having noticed you.
    /// </summary>
    public void PrimeFiring(float onSec)
    {
        _firing = true;
        _timer = onSec;
    }

    /// <summary>
    /// Advance one tick and return whether to hold the trigger. An <paramref name="offSec"/> of 0
    /// is the full-skill case and short-circuits to continuous fire.
    /// </summary>
    public bool Tick(double delta, float onSec, float offSec)
    {
        if (offSec <= 0f) return true;

        _timer -= (float)delta;
        if (_timer <= 0f)
        {
            _firing = !_firing;
            _timer = _firing ? onSec : offSec;
        }
        return _firing;
    }
}
