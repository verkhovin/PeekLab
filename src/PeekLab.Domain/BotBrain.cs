using PeekLab.Api;

namespace PeekLab.Domain;

public enum BotState { Hidden, Holding, Swinging, Fighting, Returning, Dead }

/// <summary>What the game tells a bot each tick. Head and chest are points on the target.</summary>
public readonly record struct BotInput(
    double Now, float DeltaTime, bool SeesHead, bool SeesChest,
    Vec3 Eyes, Vec3 Head, Vec3 Chest, Vec3 Position, Vec3 Velocity, bool MaySwing);

/// <summary>What the bot does this tick. Movement is keyboard input relative to the view.</summary>
/// <param name="ResetToSpot">The bot cannot walk back, so put it there.</param>
public readonly record struct BotOutput(float Pitch, float Yaw, float Forward, float Left, bool Fire, bool ResetToSpot, bool Crouch = false);

/// <summary>One bot in one rep: when it swings, when it reacts and where it aims.</summary>
public sealed class BotBrain
{
    // The turn starts halfway through the reaction, so that the first shot can come at its end.
    private const double TurnStartsAt = 0.5;
    private const float OnTarget = 0.25f;
    // CS2 is only accurate below 34% of the top speed: 73 units per second with an AK, which is also how fast it walks crouched.
    // Nobody shoots faster than that. The bullet leaves a tick later, so a standing bot, which may be speeding up, needs a margin.
    private const float AccurateSpeed = 60f, AccurateCrouched = 75f;
    private const double LeaveFightAfter = 1.0;
    private const float OvershootLimit = 32f;
    // A slide: the bot runs back until it is this fast, and only then crouches, so that it glides.
    private const float SlideSpeedMin = 90f, SlideSpeedMax = 150f;
    // In a jiggle and a slide the first bullets come this far into the reaction, to where the bot expects the player.
    private const double EarlyMin = 0.35, EarlyMax = 0.6, EarlyTurnStartsAt = 0.8;
    // Bullets in a jiggle with an automatic weapon, before the bot hides again.
    private const int JiggleShotsMin = 2, JiggleShotsMax = 4;
    // Pros shoot about 5 bullets and then stop for a moment. Far away it is fewer.
    private const float BurstShotMs = 100f, BurstPauseMinMs = 300f, BurstPauseMaxMs = 600f, Near = 600f, Far = 1400f;
    // Most pros who crouch in a fight do it this long after their first shot.
    private const double CrouchMin = 0.1, CrouchMax = 0.3, StandUpAfter = 0.3, CoverTooLow = 0.5;
    // A side step between two bursts: this far, and never further from the spot than this.
    private const float StepMin = 24f, StepMax = 56f, StepRoom = 48f;
    private const double StandUpBetween = 0.5, BackAfter = 0.7;
    // Pros come around a corner with the crosshair already about there. In half of the peeks it is within 2.5 degrees.
    private const float PreAimError = 3f;

    // These styles go straight back into cover, so the corner has to be this close to it. A run needs this much room after the corner.
    private const float CloseCorner = 90f, RunRoom = 60f;
    // A run goes on this long in the open. A shoulder peek turns around this soon, and the real peek follows after a moment.
    private const double RunMin = 0.45, RunMax = 0.9, ShoulderMin = 0.03, ShoulderMax = 0.12, AgainMin = 0.15, AgainMax = 0.5;
    private const int MostShoulders = 2;
    // A strafing bot changes sides this many times. It goes behind the corner or stops just before it, and then comes out again.
    private const int StrafesMin = 3, StrafesMax = 6, StrafeBurstMin = 2, StrafeBurstMax = 4;
    private const float StrafeIn = 28f, StrafeInOpen = 20f, StrafeOutMin = 24f, StrafeOutMax = 80f, ShortestStrafe = 16f;
    private const double StrafeWaitMin = 0.1, StrafeWaitMax = 0.4;

    private readonly BotSpot _spot;
    private readonly ModeSettings _settings;
    private readonly IRandom _random;
    private readonly SightTracker _sight = new();
    private readonly TargetMemory _target;
    private readonly double _madeAt;

    private float _pitch, _yaw;
    private (float Pitch, float Yaw)? _lastTarget;
    private (float Pitch, float Yaw) _error;
    private double _reaction, _early, _nextShot, _swingAt, _swingOn, _fightSince;
    private StrafeMotion? _motion;
    private SwingStyle _style;
    private bool _jiggle, _slide, _waiting, _heldBack;
    private bool _sliding, _crouch, _shotInView, _staysUp;
    private int _burstLeft, _jiggleShots;
    private float _slideSpeed;
    private bool _bursts, _aside;
    private StrafeMotion? _step;
    private readonly Func<Vec3, Vec3, bool> _canStep;
    private double _crouchAt = double.PositiveInfinity, _crouchedAt;
    private readonly bool _onCall;
    // The direction of this swing, and how far the bot had gone when it came into view.
    private float _way;
    private float? _corner;
    private int _shoulders, _strafes;
    private bool _strafeIn;
    private double _strafeWait;
    // Where the bot expects the player when it comes out, and how far off it is.
    private (Vec3 Place, float Pitch, float Yaw)? _expected;

    /// <param name="position">Where the bot really stands, including the random shift.</param>
    /// <param name="waits">It stays hidden until <see cref="Activate"/>.</param>
    /// <param name="onCall">It also waits again after every swing.</param>
    /// <param name="canStep">Whether a player can walk straight from one place to another. Null means always.</param>
    public BotBrain(BotPlan plan, Vec3 position, ModeSettings settings, IRandom random, double now, bool waits = false, bool onCall = false,
        Func<Vec3, Vec3, bool>? canStep = null)
    {
        if (plan.Swings && plan.Spot.Swing is null)
            throw new ArgumentException($"Spot '{plan.Spot.Id}' has no swing data.", nameof(plan));
        (_spot, _settings, _random, Home, _yaw) = (plan.Spot, settings, random, position, plan.Spot.Yaw);
        _madeAt = now;
        _canStep = canStep ?? ((_, _) => true);
        _target = new(settings.TrackingDelayMs / 1000.0);
        Swings = plan.Swings;
        State = Swings ? BotState.Hidden : BotState.Holding;
        _onCall = Swings && onCall;
        _waiting = Swings && (waits || _onCall);
        if (Swings) PlanSwing(now);
        NewError();
    }

    public BotState State { get; private set; }
    public bool Swings { get; }
    public Vec3 Home { get; }
    /// <summary>On call, and free for the next swing.</summary>
    public bool IsReady => _onCall && _waiting && State == BotState.Hidden;
    public int Sightings => _sight.Count;
    public bool SeesPlayer => _sight.Visible;
    /// <summary>When the current unbroken view of the player began.</summary>
    public double SeesSince => _sight.VisibleSince;
    /// <summary>When the current reaction ends, or null when the bot does not see the player.</summary>
    public double? ReactsAt => _sight.Visible ? _sight.VisibleSince + _reaction : null;
    public bool IsOut => Swings && State is (BotState.Swinging or BotState.Fighting or BotState.Returning);

    /// <summary>On its way back into cover while shooting, first running and then crouching.</summary>
    public bool IsSliding => _sliding && State == BotState.Returning;
    /// <summary>What it does in this swing, or did in the last one.</summary>
    public SwingStyle Style => _style;
    /// <summary>The same, but only while it is out and has come into view. Before that, it may still change its mind.</summary>
    public SwingStyle? ShownStyle => IsOut && _corner is not null ? _style : null;
    private bool Crouches => _crouch || _spot.Stance == Stance.Crouch;

    public event Action<int>? Spotted;
    public event Action<string>? Warning;

    /// <summary>How long the player has been in view without a break.</summary>
    public double InViewFor(double now) => _sight.Visible ? now - _sight.VisibleSince : 0;

    /// <summary>The rep begins. The wait before the first swing starts now, and not when the bot was placed.</summary>
    public void Start(double now) => _swingAt += now - _madeAt;

    /// <summary>Lets a waiting bot start to swing.</summary>
    /// <param name="after">Seconds. Null means its usual random delay.</param>
    public void Activate(double now, double? after = null)
    {
        if (!_waiting) return;
        _waiting = false;
        if (after is { } wait) _swingAt = now + wait;
        else PlanSwing(now);
    }

    public void Die() => State = BotState.Dead;

    public BotOutput Tick(in BotInput input)
    {
        if (State == BotState.Dead) return new(_pitch, _yaw, 0, 0, false, false, Crouches);

        var now = input.Now;
        if (_sight.Update(now, input.SeesHead || input.SeesChest))
        {
            var ms = _sight.Count == 1 ? _settings.ReactionMs : _settings.RepeekReactionMs;
            _reaction = Math.Max(0, ms + _random.Range(-_settings.ReactionSpreadMs, _settings.ReactionSpreadMs)) / 1000;
            _early = _reaction * _random.Range(EarlyMin, EarlyMax);
            Spotted?.Invoke(_sight.Count);
            // The mode may end the rep in that event.
            if (State == BotState.Dead) return new(_pitch, _yaw, 0, 0, false, false, Crouches);
            _shotInView = false;
            _burstLeft = 0;
            if (State == BotState.Swinging && _corner is null) FitStyle();
        }

        if (_sight.Visible) _target.See(now, input.Head, input.Chest);
        else _target.Forget();

        ChangeStance(input);
        var (forward, left, reset) = Move(input);

        var onTarget = Aim(input);
        // A jiggle and a slide are short, so the bot shoots before its aim is good. It still has to be slow.
        var quick = _sight.Visible && now >= _sight.VisibleSince + _early
            && (_slide && State is BotState.Swinging or BotState.Fighting || IsSliding
                || _jiggle && _jiggleShots > 0 && State is BotState.Swinging or BotState.Fighting);
        var fire = now >= _nextShot && input.Velocity.FlatLength <= (Crouches ? AccurateCrouched : AccurateSpeed)
            && (quick || onTarget && !_jiggle && State == BotState.Fighting && now >= ReactsAt);
        if (fire)
        {
            if (!_shotInView) _bursts = _slide || Settings.IsAutomatic(_settings.BotWeapon) && _random.Next() < _settings.BurstChance;
            _nextShot = now + (_bursts ? UntilNextInBurst((input.Head - input.Eyes).FlatLength) : _settings.ShotIntervalMs) / 1000.0;
            // Inside a burst only the recoil moves the bullets apart.
            if (_burstLeft == 0)
            {
                NewError();
                if (_shotInView && !quick && _strafes == 0) Evade(input);
            }
            if (!_shotInView && !_crouch && !quick && !_staysUp && _random.Next() < _settings.CrouchChance)
                _crouchAt = now + _random.Range(CrouchMin, CrouchMax);
            if (_jiggle) _jiggleShots--;
            _shotInView = true;
            // The burst is over, so it moves before the next one.
            if (_burstLeft == 0 && _strafes > 0) Strafe(input);
        }
        return new(_pitch, _yaw, forward, left, fire, reset, Crouches);
    }

    /// <summary>Long bursts up close, short ones at a distance, and one to three bullets far away.</summary>
    private double UntilNextInBurst(float distance)
    {
        var (least, most) = distance < Near ? (4, 8) : distance < Far ? (3, 5) : (1, 3);
        if (_strafes > 0) (least, most) = (Math.Min(least, StrafeBurstMin), Math.Min(most, StrafeBurstMax));
        if (_burstLeft == 0) _burstLeft = least + (int)(_random.Next() * (most - least + 1));
        return --_burstLeft > 0 ? BurstShotMs : _random.Range(BurstPauseMinMs, BurstPauseMaxMs);
    }

    /// <summary>Makes itself hard to hit until the next shot: a step to the side, or up or down.</summary>
    private void Evade(in BotInput input)
    {
        if (_random.Next() < _settings.DodgeChance && StepAside(input))
        {
            _crouch = false;
            _crouchAt = double.PositiveInfinity;
        }
        else if (_crouch) _crouch = _random.Next() >= StandUpBetween;
        else if (!_staysUp && _random.Next() < _settings.CrouchChance) _crouchAt = input.Now;
    }

    /// <summary>A swinging bot steps along the line of its swing, so that it still finds the way back. Others step across the line to the player.</summary>
    private bool StepAside(in BotInput input)
    {
        var length = (float)_random.Range(StepMin, StepMax);
        var across = Swings ? _spot.Yaw + 90 : AimMath.AnglesTo(input.Eyes, input.Head).Yaw + 90;
        var first = _random.Next() < 0.5 ? 0 : 180;
        foreach (var yaw in (float[])[across + first, across + 180 - first])
        {
            var (sin, cos) = MathF.SinCos(yaw * MathF.PI / 180);
            var to = new Vec3(input.Position.X + cos * length, input.Position.Y + sin * length, input.Position.Z);
            if ((to - Home).FlatLength > (Swings ? _spot.Swing!.MaxDistance : StepRoom) || !_canStep(input.Position, to)) continue;
            _step = new(input.Position, yaw, length, input.Now);
            _aside = true;
            return true;
        }
        return false;
    }

    /// <summary>Goes back to the corner, or out again, along the line of the swing.</summary>
    private void Strafe(in BotInput input)
    {
        var (sin, cos) = MathF.SinCos(_way * MathF.PI / 180);
        var from = input.Position - Home;
        var (at, corner, most) = (from.X * cos + from.Y * sin, _corner ?? 0, _spot.Swing!.MaxDistance);
        _strafes--;
        _strafeIn = !_strafeIn;
        _strafeWait = _random.Range(StrafeWaitMin, StrafeWaitMax);
        var to = _strafeIn
            ? Math.Clamp(corner + (float)_random.Range(-StrafeIn, StrafeInOpen), 0, most)
            : Math.Min(most, corner + (float)_random.Range(StrafeOutMin, StrafeOutMax));
        var length = MathF.Abs(to - at);
        if (length < ShortestStrafe) return;
        var way = to > at ? 1 : -1;
        if (!_canStep(input.Position, new(input.Position.X + cos * way * length, input.Position.Y + sin * way * length, input.Position.Z))) return;
        _step = new(input.Position, way > 0 ? _way : _way + 180, length, input.Now);
        _crouch = false;
        _crouchAt = double.PositiveInfinity;
    }

    /// <summary>Crouches some time after the first shot, or in a slide once it is fast enough. Stands up when the player is gone.</summary>
    private void ChangeStance(in BotInput input)
    {
        var now = input.Now;
        if (State == BotState.Fighting && now >= _crouchAt)
        {
            _crouchAt = double.PositiveInfinity;
            if (_sight.Visible) (_crouch, _crouchedAt) = (true, now);
        }
        else if (IsSliding && !_crouch && _sight.Visible && SpeedTowardHome(input) >= _slideSpeed) (_crouch, _crouchedAt) = (true, now);
        else if (_crouch && !_sight.Visible && _sight.HiddenFor(now) > StandUpAfter)
        {
            // It lost the player by crouching, so it does not try that again. After a slide it is in cover, and runs the rest of the way.
            _staysUp |= !_sliding && now - _crouchedAt < CoverTooLow + StandUpAfter;
            _crouch = _sliding = false;
        }
    }

    private float SpeedTowardHome(in BotInput input)
    {
        var (way, v) = (Home - input.Position, input.Velocity);
        return way.FlatLength < 1 ? 0 : (way.X * v.X + way.Y * v.Y) / way.FlatLength;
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
                if (!input.MaySwing) { _heldBack = !_onCall; break; }
                // Another bot was out. A new delay keeps this one from coming out at the same moment.
                if (_heldBack) { _heldBack = false; PlanSwing(now); break; }
                StartSwing(now, input.Head);
                return Step(input);

            case BotState.Swinging:
                // A slide does not stop. The bot goes straight for the other key and keeps it down.
                if (_slide && _sight.Visible && (now - _sight.VisibleSince >= _swingOn || _motion!.State == StrafeMotion.Status.Braking))
                {
                    _sliding = true;
                    return Return(input, null);
                }
                // It only shows itself, so that the player shoots too early.
                if (_style == SwingStyle.Shoulder && _sight.Visible && (now - _sight.VisibleSince >= _swingOn || _motion!.State == StrafeMotion.Status.Braking))
                    return Return(input, null);
                // Pros stop soon after they come into view, no matter how far away the corner was.
                if (_sight.Visible && now - _sight.VisibleSince >= _swingOn) _motion!.Stop(now);
                var keys = Step(input);
                if (_style == SwingStyle.Crouch && !_crouch && !_staysUp && _sight.Visible && _motion!.State == StrafeMotion.Status.Braking)
                    (_crouch, _crouchedAt) = (true, now);
                if (_motion!.State == StrafeMotion.Status.Stuck)
                    return Return(input, $"stuck after {_motion.Travelled:F0} units of a swing");
                if ((input.Position - Home).FlatLength > _spot.Swing!.MaxDistance + OvershootLimit)
                    return Return(input, $"went {(input.Position - Home).FlatLength:F0} units from its spot, the limit is {_spot.Swing.MaxDistance:F0}");
                if (_motion.State != StrafeMotion.Status.Done) return keys;
                if (_jiggle && (!_sight.Visible || _jiggleShots <= 0) || _style == SwingStyle.Shoulder) return Return(input, null);
                // Nobody came into view, so there was nothing to slide away from.
                _slide = false;
                State = BotState.Fighting;
                _fightSince = now;
                break;

            case BotState.Fighting when _jiggle && (!_sight.Visible || _jiggleShots <= 0):
                return Return(input, null);

            case BotState.Fighting when _step is not null:
                var step = _step.Step(now, input.Position, input.Velocity, _yaw);
                if (_step.State is StrafeMotion.Status.Done or StrafeMotion.Status.Stuck) _step = null;
                return (step.Forward, step.Left, false);

            case BotState.Fighting when _strafes > 0 && !_sight.Visible && _sight.HiddenFor(now) > _strafeWait && now - _fightSince > _strafeWait:
                Strafe(input);
                break;

            case BotState.Fighting when !Swings && !_sight.Visible:
                if (!_aside) State = BotState.Holding;
                // It stepped out of view. It waits a moment, and then takes its place again.
                else if (_sight.HiddenFor(now) > BackAfter) return Return(input, null);
                break;

            case BotState.Returning when !Swings && _sight.Visible:
                State = BotState.Fighting;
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
                State = Swings ? BotState.Hidden : BotState.Holding;
                _jiggle = _slide = _sliding = _crouch = _aside = false;
                _burstLeft = _strafes = 0;
                // The real peek comes right after a shoulder peek, and nobody has to call it.
                if (Swings && _shoulders > 0) _swingAt = now + _random.Range(AgainMin, AgainMax);
                else
                {
                    _waiting |= _onCall;
                    if (Swings) PlanSwing(now);
                }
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
        _step = null;
        _strafes = 0;
        var (_, yaw) = AimMath.AnglesTo(input.Position, Home);
        _motion = new StrafeMotion(input.Position, yaw, (Home - input.Position).FlatLength, input.Now);
        return Step(input);
    }

    private void PlanSwing(double now) =>
        _swingAt = now + _random.Range(_spot.Swing!.MinDelayMs, _spot.Swing.MaxDelayMs) / 1000;

    private void StartSwing(double now, Vec3 player)
    {
        var (sin, cos) = Math.SinCos(_random.Range(0, 2 * Math.PI));
        var off = _random.Range(0, PreAimError);
        _expected = (player, (float)(sin * off / 2), (float)(cos * off));
        var swing = _spot.Swing!;
        var side = _random.Pick(swing.Directions);
        _way = _spot.Yaw + (side == Side.Left ? 90 : -90);
        _corner = null;
        Begin(PickStyle(swing.Styles));
        _motion = new StrafeMotion(Home, _way, swing.MaxDistance, now);
        State = BotState.Swinging;
    }

    private void Begin(SwingStyle style)
    {
        (_style, _jiggle, _slide) = (style, style == SwingStyle.Jiggle, style == SwingStyle.Slide);
        // After a few shoulder peeks the real one has to come.
        _shoulders = style == SwingStyle.Shoulder ? _shoulders + 1 : 0;
        _swingOn = style switch
        {
            SwingStyle.Jiggle => _random.Range(_settings.JiggleMinMs, _settings.JiggleMaxMs) / 1000,
            SwingStyle.Shoulder => _random.Range(ShoulderMin, ShoulderMax),
            SwingStyle.Run => _random.Range(RunMin, RunMax),
            // A slide needs room to get fast again on the way back, so it is one of the longer swings.
            SwingStyle.Slide => _random.Range((_settings.SwingMinMs + _settings.SwingMaxMs) / 2f, _settings.SwingMaxMs) / 1000,
            _ => _random.Range(_settings.SwingMinMs, _settings.SwingMaxMs) / 1000,
        };
        _slideSpeed = (float)_random.Range(SlideSpeedMin, SlideSpeedMax);
        _jiggleShots = Settings.IsAutomatic(_settings.BotWeapon) ? JiggleShotsMin + (int)(_random.Next() * (JiggleShotsMax - JiggleShotsMin + 1)) : 1;
        _strafes = style == SwingStyle.Strafe ? StrafesMin + (int)(_random.Next() * (StrafesMax - StrafesMin + 1)) : 0;
        _strafeIn = false;
    }

    /// <summary>
    /// All styles run out in the same way, so the bot can still change its mind when it comes into view. Only then it knows
    /// how far the corner is from its cover, and which styles make sense there.
    /// </summary>
    private void FitStyle()
    {
        _corner = Math.Max(0, _motion!.Travelled);
        if (Fits(_style)) return;
        var others = _spot.Swing!.Styles.Where(Fits).ToList();
        if (others.Count > 0) Begin(PickStyle(others));

        bool Fits(SwingStyle style) => style switch
        {
            SwingStyle.Jiggle or SwingStyle.Slide or SwingStyle.Shoulder => _corner <= CloseCorner,
            SwingStyle.Run => _spot.Swing!.MaxDistance - _corner >= RunRoom,
            _ => true,
        };
    }

    /// <summary>The chances are shares of all swings, and the rest are wide. When a spot allows only some styles, these keep their proportions.</summary>
    private SwingStyle PickStyle(IReadOnlyList<SwingStyle> styles)
    {
        if (_shoulders >= MostShoulders) styles = styles.Any(s => s != SwingStyle.Shoulder) ? styles.Where(s => s != SwingStyle.Shoulder).ToList() : [SwingStyle.Wide];
        if (styles.Count == 1) return styles[0];
        var shares = styles.Select(Share).ToList();
        if (shares.Sum() <= 0) return _random.Pick(styles);
        var roll = _random.Next() * shares.Sum();
        for (var i = 0; i < styles.Count; i++)
            if ((roll -= shares[i]) < 0) return styles[i];
        return styles[shares.FindLastIndex(s => s > 0)];
    }

    private double Share(SwingStyle style) => style switch
    {
        SwingStyle.Jiggle => _settings.JiggleChance,
        SwingStyle.Slide => _settings.SlideChance,
        SwingStyle.Shoulder => _settings.ShoulderChance,
        SwingStyle.Strafe => _settings.StrafeChance,
        SwingStyle.Run => _settings.RunChance,
        SwingStyle.Crouch => _settings.CrouchSwingChance,
        _ => Math.Max(0, 1.0 - _settings.JiggleChance - _settings.SlideChance - _settings.ShoulderChance - _settings.StrafeChance - _settings.RunChance - _settings.CrouchSwingChance),
    };

    /// <summary>Turns toward the player once the reaction is far enough. Returns true when the view is on target.</summary>
    private bool Aim(in BotInput input)
    {
        if (!_sight.Visible || input.Now < _sight.VisibleSince + _reaction * (_jiggle || _slide ? EarlyTurnStartsAt : TurnStartsAt)
            || State is not (BotState.Fighting or BotState.Swinging) && !IsSliding)
        {
            _lastTarget = null;
            // Keeps the crosshair on the place where the player should be, also on the way back.
            if (_expected is { } e && State is BotState.Swinging or BotState.Returning or BotState.Fighting)
            {
                var (p, y) = AimMath.AnglesTo(input.Eyes, e.Place);
                (_pitch, _yaw, _) = AimMath.TurnStep(_pitch, _yaw, p + e.Pitch, y + e.Yaw, input.DeltaTime);
            }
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
