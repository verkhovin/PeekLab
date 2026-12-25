using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>Collects what happens in one rep.</summary>
public sealed class RepRecorder(double start, int bots = 1)
{
    // A bullet and the damage it does arrive in the same tick.
    private const double SameShot = 0.05;

    private double _exposed, _killTime, _firstBulletAt = double.NegativeInfinity;
    private bool _visible, _fired;
    private int _peeks, _firstBullets, _firstHits, _kills, _headshots;

    public void Sighting()
    {
        _peeks++;
        _fired = false;
    }

    public void Tick(double deltaTime, bool visible)
    {
        _visible = visible;
        if (visible) _exposed += deltaTime;
    }

    /// <summary>Only the first bullet of each peek counts. Shots at a hidden bot do not.</summary>
    public void PlayerFired(double now)
    {
        if (!_visible || _fired) return;
        _fired = true;
        _firstBullets++;
        _firstBulletAt = now;
    }

    public void PlayerHit(double now)
    {
        if (now - _firstBulletAt > SameShot) return;
        _firstHits++;
        _firstBulletAt = double.NegativeInfinity;
    }

    /// <param name="inView">Seconds that the bot had been in view.</param>
    public void Kill(bool headshot, double inView = 0)
    {
        _kills++;
        _killTime += inView;
        if (headshot) _headshots++;
    }

    public RepResult Finish(double now, string arenaId, RepOutcome outcome, string? killedBy = null) => new(
        arenaId, outcome, TimeSpan.FromSeconds(now - start), _peeks, TimeSpan.FromSeconds(_exposed),
        _firstBullets, _firstHits, _kills, _headshots, bots, TimeSpan.FromSeconds(_killTime), killedBy);
}
