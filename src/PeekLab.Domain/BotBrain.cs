using PeekLab.Api;

namespace PeekLab.Domain;

public enum BotState { Hidden, Holding, Swinging, Fighting, Returning, Dead }

/// <summary>What the game tells a bot each tick. Head and chest are points on the target.</summary>
public readonly record struct BotInput(
    double Now, float DeltaTime, bool SeesHead, bool SeesChest,
    Vec3 Eyes, Vec3 Head, Vec3 Chest, Vec3 Position, Vec3 Velocity, bool MaySwing);

/// <summary>What the bot does this tick. Movement is keyboard input relative to the view.</summary>
/// <param name="ResetToSpot">The bot cannot walk back, so put it there.</param>
public readonly record struct BotOutput(float Pitch, float Yaw, float Forward, float Left, bool Fire, bool ResetToSpot);

/// <summary>One bot in one rep: when it swings, when it reacts and where it aims.</summary>
public sealed class BotBrain
{
    // The turn starts halfway through the reaction, so that the first shot can come at its end.
    private const double TurnStartsAt = 0.5;
    private const float OnTarget = 0.25f, AccurateSpeed = 60f;
    private const double LeaveFightAfter = 1.0;
    private const float OvershootLimit = 32f;

    private readonly BotSpot _spot;
    private readonly ModeSettings _settings;
    private readonly IRandom _random;
    private readonly SightTracker _sight = new();
    private readonly TargetMemory _target;
    private readonly double _madeAt;

    private float _pitch, _yaw;
    private (float Pitch, float Yaw)? _lastTarget;
    private (float Pitch, float Yaw) _error;
    private double _reaction, _nextShot, _swingAt, _swingOn, _fightSince;
    private StrafeMotion? _motion;
    private bool _jiggle, _waiting, _heldBack;

    /// <param name="position">Where the bot really stands, including the random shift.</param>
    public BotBrain(BotPlan plan, Vec3 position, ModeSettings settings, IRandom random, double now)
    {
        if (plan.Swings && plan.Spot.Swing is null)
            throw new ArgumentException($"Spot '{plan.Spot.Id}' has no swing data.", nameof(plan));
        (_spot, _settings, _random, Home, _yaw) = (plan.Spot, settings, random, position, plan.Spot.Yaw);
        _madeAt = now;
        _target = new(settings.TrackingDelayMs / 1000.0);
        Swings = plan.Swings;
        State = Swings ? BotState.Hidden : BotState.Holding;
        _waiting = Swings && plan.Waits;
        if (Swings) PlanSwing(now);
        NewError();
    }

    public BotState State { get; private set; }
    public bool Swings { get; }
    public Vec3 Home { get; }
    public int Sightings => _sight.Count;
    public bool SeesPlayer => _sight.Visible;
    /// <summary>When the current unbroken view of the player began.</summary>
    public double SeesSince => _sight.VisibleSince;
    /// <summary>When the current reaction ends, or null when the bot does not see the player.</summary>
    public double? ReactsAt => _sight.Visible ? _sight.VisibleSince + _reaction : null;
    public bool IsOut => State is BotState.Swinging or BotState.Fighting or BotState.Returning && Swings;

    public event Action<int>? Spotted;
    public event Action<string>? Warning;

    /// <summary>How long the player has been in view without a break.</summary>
    public double InViewFor(double now) => _sight.Visible ? now - _sight.VisibleSince : 0;

    /// <summary>The rep begins. The wait before the first swing starts now, and not when the bot was placed.</summary>
    public void Start(double now) => _swingAt += now - _madeAt;

    /// <summary>Lets a waiting bot start to swing, after its usual random delay.</summary>
    public void Activate(double now)
    {
        if (!_waiting) return;
        _waiting = false;
        PlanSwing(now);
    }

    public void Die() => State = BotState.Dead;

    public BotOutput Tick(in BotInput input)
    {
        if (State == BotState.Dead) return new(_pitch, _yaw, 0, 0, false, false);

        var now = input.Now;
        if (_sight.Update(now, input.SeesHead || input.SeesChest))
        {
            var ms = _sight.Count == 1 ? _settings.ReactionMs : _settings.RepeekReactionMs;
            _reaction = Math.Max(0, ms + _random.Range(-_settings.ReactionSpreadMs, _settings.ReactionSpreadMs)) / 1000;
            Spotted?.Invoke(_sight.Count);
            // The mode may end the rep in that event.
            if (State == BotState.Dead) return new(_pitch, _yaw, 0, 0, false, false);
        }

        if (_sight.Visible) _target.See(now, input.Head, input.Chest);
        else _target.Forget();

        var (forward, left, reset) = Move(input);

        var onTarget = Aim(input);
        var fire = onTarget && State == BotState.Fighting && now >= ReactsAt && now >= _nextShot
            && input.Velocity.FlatLength <= AccurateSpeed;
        if (fire)
        {
            _nextShot = now + _settings.ShotIntervalMs / 1000.0;
            NewError();
        }
        return new(_pitch, _yaw, forward, left, fire, reset);
    }

    private (float Forward, float Left, bool Reset) Move(in BotInput input)
    {
        var now = input.Now;
        switch (State)
        {
            case BotState.Holding when _sight.Visible:
                State = BotState.Fighting;
                break;

            // The player walked up to it, so it does not wait for its swing.
            case BotState.Hidden when _sight.Visible:
                State = BotState.Fighting;
                _fightSince = now;
                break;

            case BotState.Hidden when !_waiting && now >= _swingAt:
                if (!input.MaySwing) { _heldBack = true; break; }
                // Another bot was out. A new delay keeps this one from coming out at the same moment.
                if (_heldBack) { _heldBack = false; PlanSwing(now); break; }
                StartSwing(now);
                return Step(input);

            case BotState.Swinging:
                // Pros stop soon after they come into view, no matter how far away the corner was.
                if (_sight.Visible && now - _sight.VisibleSince >= _swingOn) _motion!.Stop(now);
                var keys = Step(input);
                if (_motion!.State == StrafeMotion.Status.Stuck)
                    return Return(input, $"stuck after {_motion.Travelled:F0} units of a swing");
                if ((input.Position - Home).FlatLength > _spot.Swing!.MaxDistance + OvershootLimit)
                    return Return(input, $"went {(input.Position - Home).FlatLength:F0} units from its spot, the limit is {_spot.Swing.MaxDistance:F0}");
                if (_motion.State != StrafeMotion.Status.Done) return keys;
                if (_jiggle) return Return(input, null);
                State = BotState.Fighting;
                _fightSince = now;
                break;

            case BotState.Fighting when !Swings && !_sight.Visible:
                State = BotState.Holding;
                break;

            case BotState.Fighting when Swings && !_sight.Visible
                && now - _fightSince > LeaveFightAfter && _sight.HiddenFor(now) > LeaveFightAfter:
                return Return(input, null);

            case BotState.Returning:
                var back = Step(input);
                if (_motion!.State is StrafeMotion.Status.Moving or StrafeMotion.Status.Braking) return back;
                var off = (input.Position - Home).FlatLength;
                var reset = _motion.State == StrafeMotion.Status.Stuck || off > OvershootLimit;
                if (reset) Warning?.Invoke($"could not walk back, still {off:F0} units from its spot");
                State = BotState.Hidden;
                PlanSwing(now);
                return (0, 0, reset);
        }
        return (0, 0, false);
    }

    private (float, float, bool) Step(in BotInput input)
    {
        var (forward, left) = _motion!.Step(input.Now, input.Position, input.Velocity, _yaw);
        return (forward, left, false);
    }

    private (float, float, bool) Return(in BotInput input, string? warning)
    {
        if (warning is not null) Warning?.Invoke(warning);
        State = BotState.Returning;
        var (_, yaw) = AimMath.AnglesTo(input.Position, Home);
        _motion = new StrafeMotion(input.Position, yaw, (Home - input.Position).FlatLength, input.Now);
        return Step(input);
    }

    private void PlanSwing(double now) =>
        _swingAt = now + _random.Range(_spot.Swing!.MinDelayMs, _spot.Swing.MaxDelayMs) / 1000;

    private void StartSwing(double now)
    {
        var swing = _spot.Swing!;
        var side = _random.Pick(swing.Directions);
        _jiggle = swing.Styles.Contains(SwingStyle.Jiggle)
            && (!swing.Styles.Contains(SwingStyle.Wide) || _random.Next() < _settings.JiggleChance);
        _swingOn = (_jiggle
            ? _random.Range(_settings.JiggleMinMs, _settings.JiggleMaxMs)
            : _random.Range(_settings.SwingMinMs, _settings.SwingMaxMs)) / 1000;
        _motion = new StrafeMotion(Home, _spot.Yaw + (side == Side.Left ? 90 : -90), swing.MaxDistance, now);
        State = BotState.Swinging;
    }

    /// <summary>Turns toward the player once the reaction is far enough. Returns true when the view is on target.</summary>
    private bool Aim(in BotInput input)
    {
        if (!_sight.Visible || input.Now < _sight.VisibleSince + _reaction * TurnStartsAt
            || State is not (BotState.Fighting or BotState.Swinging) || (State == BotState.Swinging && _jiggle))
        {
            _lastTarget = null;
            return false;
        }
        var (pitch, yaw) = AimMath.AnglesTo(input.Eyes, _target.Guess(input.Now, input.SeesHead));
        // Follow a moving player, then close the remaining gap with an eased turn.
        if (_lastTarget is { } last)
        {
            _pitch += pitch - last.Pitch;
            _yaw = AimMath.NormalizeYaw(_yaw + AimMath.NormalizeYaw(yaw - last.Yaw));
        }
        _lastTarget = (pitch, yaw);
        float error;
        (_pitch, _yaw, error) = AimMath.TurnStep(_pitch, _yaw, pitch + _error.Pitch, yaw + _error.Yaw, input.DeltaTime);
        return error <= OnTarget;
    }

    private void NewError()
    {
        var (sin, cos) = Math.SinCos(_random.Range(0, 2 * Math.PI));
        var size = _random.Range(0, _settings.AimErrorDeg);
        _error = ((float)(sin * size), (float)(cos * size));
    }
}
