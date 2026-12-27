using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>A bot as the director sees it.</summary>
public interface ISwinger
{
    BotSpot Spot { get; }
    bool IsAlive { get; }
    /// <summary>Hidden and waiting. Not while it swings, fights or walks back.</summary>
    bool IsReady { get; }
    /// <param name="after">Null means the random wait of its spot.</param>
    void Activate(TimeSpan? after = null);
}

/// <summary>
/// Decides when bots swing, in the same way for every mode. What the arena says comes first: the zone that calls a bot, and the
/// bot whose death it trades. The settings decide the rest. A mode only chooses who plays, and when the rep is won.
/// </summary>
public sealed class SwingDirector
{
    // The first peek does not come at once, and two that come together are not exactly even.
    private const double FirstMinMs = 400, FirstMaxMs = 1200, TogetherMaxMs = 250;
    private const double TradeMinMs = 200, TradeMaxMs = 700;
    // Bots within this many units of the route are close enough to come together or to trade.
    private const float Near = 300;
    // With the same start and the same speed, a bot with a longer way comes into view later.
    private const double RunSpeed = 225;

    private readonly ModeSettings _settings;
    private readonly IRandom _random;
    /// <summary>Those that wait for the death of another bot, and all others.</summary>
    private readonly List<ISwinger> _partners, _bots;
    /// <summary>How far along the route each zone is.</summary>
    private readonly float[] _along;
    /// <summary>The zone that calls each bot. -1 is the start of the rep.</summary>
    private readonly Dictionary<ISwinger, int> _zone = [];
    /// <summary>Bots that always come out together.</summary>
    private readonly Dictionary<ISwinger, List<ISwinger>> _groups = [];
    private readonly HashSet<ISwinger> _called = [];
    private double _now, _nextAt;
    private int _entered;
    private ISwinger? _last;

    /// <param name="bots">Only the bots that swing.</param>
    public SwingDirector(ArenaDefinition arena, PlayerSpawn spawn, ModeSettings settings, IRandom random, IEnumerable<ISwinger> bots)
    {
        (_settings, _random) = (settings, random);
        var all = bots.ToList();
        (_partners, _bots) = (all.Where(b => b.Spot.IsPartner()).ToList(), all.Where(b => !b.Spot.IsPartner()).ToList());
        var route = arena.Route;
        _along = new float[route.Count];
        var (walked, from) = (0f, spawn.Position);
        for (var i = 0; i < route.Count; i++) (_along[i], from) = (walked += (route[i].Position - from).FlatLength, route[i].Position);

        List<(ISwinger Bot, float At)> free = [];
        foreach (var bot in _bots)
        {
            _zone[bot] = route.ToList().FindIndex(z => z.Activates.Contains(bot.Spot.Id));
            if (_zone[bot] >= 0 || route.Count == 0) continue;
            // The arena does not say when, so the bot comes shortly before the player reaches it.
            var at = PlaceOnRoute(route, spawn.Position, bot.Spot.Position);
            _zone[bot] = Array.FindLastIndex(_along, a => a <= at - Near);
            free.Add((bot, at));
        }

        // In one zone they come together, unless the arena gives them different waits.
        foreach (var group in _bots.Except(free.Select(f => f.Bot)).Where(b => _zone[b] >= 0).GroupBy(b => (_zone[b], b.Spot.Swing!.MinDelayMs, b.Spot.Swing.MaxDelayMs)))
            if (group.Count() > 1) Join(group.ToList());
        free = free.OrderBy(f => f.At).ToList();
        for (var i = 1; i < free.Count && settings.MaxActiveSwingers > 1; i++)
        {
            var (one, two) = (free[i - 1], free[i]);
            if (_zone[one.Bot] < 0 || _groups.ContainsKey(one.Bot) || two.At - one.At > Near || random.Next() >= settings.DoublePeekChance) continue;
            Join([one.Bot, two.Bot]);
            // Both wait for the second zone. The first one can still be seen from there.
            _zone[one.Bot] = _zone[two.Bot];
        }
    }

    private void Join(List<ISwinger> bots)
    {
        foreach (var bot in bots) _groups[bot] = bots;
    }

    /// <summary>The rep begins.</summary>
    public void Start()
    {
        if (_along.Length > 0)
        {
            foreach (var bot in _bots.Where(b => _zone[b] < 0)) Call(bot);
            return;
        }
        // Without a route everybody is near, and they come one after the other.
        _called.UnionWith(_bots);
        _nextAt = _random.Range(FirstMinMs, FirstMaxMs);
    }

    /// <summary>The player entered a zone of the route.</summary>
    public void Enter(int zone)
    {
        _entered = Math.Max(_entered, zone + 1);
        foreach (var bot in _bots.Where(b => _zone[b] == zone && !_called.Contains(b)).ToList())
            if (bot is { IsAlive: true, IsReady: true }) Call(bot);
    }

    /// <summary>Bots that were called and are back in cover come out again, one after the other.</summary>
    public void Tick(double nowMs)
    {
        _now = nowMs;
        var ready = _bots.Where(b => b.IsAlive && b.IsReady && _called.Contains(b)).ToList();
        var free = _settings.MaxActiveSwingers - _bots.Count(b => b.IsAlive && !b.IsReady);
        // Somebody has to leave first, and then the next one still takes a moment.
        if (free <= 0 || ready.Count == 0) _nextAt = Math.Max(_nextAt, _now + _settings.PeekGapMinMs);
        if (_now < _nextAt || free <= 0 || ready.Count == 0) return;

        // The latest zone, because the player has often left the view of the others. Not the same one twice in a row when there is a choice.
        var latest = ready.Max(b => _zone[b]);
        ready.RemoveAll(b => _zone[b] != latest);
        var first = Take();
        var alone = Call(first, 0) == 1;
        if (alone && free > 1 && ready.Count > 0 && _random.Next() < _settings.DoublePeekChance) Call(Take(), _random.Range(0, TogetherMaxMs));
        _nextAt = _now + _random.Range(_settings.PeekGapMinMs, _settings.PeekGapMaxMs);

        ISwinger Take()
        {
            var others = ready.Where(b => b != _last).ToList();
            _last = _random.Pick(others.Count > 0 ? others : ready);
            ready.Remove(_last);
            return _last;
        }
    }

    /// <summary>A bot died. Its partners trade it, or else somebody near may do it.</summary>
    public void Killed(string spotId)
    {
        var partners = _partners.Where(b => b.IsAlive && b.Spot.Swing!.AfterDeathOf == spotId).ToList();
        foreach (var partner in partners) partner.Activate();
        if (partners.Count > 0 || _random.Next() >= _settings.TradeChance) return;
        var walked = _entered > 0 ? _along[_entered - 1] : 0;
        var next = _bots.Where(b => b.IsAlive && b.IsReady && (_called.Contains(b) || _zone[b] is var z and >= 0 && _along[z] - walked <= Near))
            .MaxBy(b => (_called.Contains(b), _zone[b]));
        if (next is not null) Call(next, _random.Range(TradeMinMs, TradeMaxMs));
    }

    /// <summary>Calls a bot and those that come with it, so that they arrive at the same moment. Returns how many came.</summary>
    private int Call(ISwinger bot, double? waitMs = null)
    {
        var all = _groups.TryGetValue(bot, out var group) ? group.Where(b => b.IsAlive && b.IsReady).ToList() : [bot];
        _called.UnionWith(all);
        if (all.Count == 1) bot.Activate(waitMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null);
        else
        {
            var wait = waitMs ?? _random.Range(bot.Spot.Swing!.MinDelayMs, bot.Spot.Swing.MaxDelayMs);
            var longest = all.Max(b => b.Spot.Swing!.MaxDistance);
            foreach (var b in all) b.Activate(TimeSpan.FromSeconds(wait / 1000 + (longest - b.Spot.Swing!.MaxDistance) / RunSpeed));
        }
        _nextAt = Math.Max(_nextAt, _now + _random.Range(_settings.PeekGapMinMs, _settings.PeekGapMaxMs));
        return all.Count;
    }

    /// <summary>How far the player has walked where the route is closest to a place.</summary>
    private static float PlaceOnRoute(IReadOnlyList<RouteZone> route, Vec3 from, Vec3 place)
    {
        var (walked, best, at) = (0f, float.MaxValue, 0f);
        foreach (var zone in route)
        {
            var (way, to) = (zone.Position - from, place - from);
            var length = way.FlatLength;
            var share = length < 1 ? 0 : Math.Clamp((to.X * way.X + to.Y * way.Y) / (length * length), 0, 1);
            var away = new Vec3(to.X - way.X * share, to.Y - way.Y * share, 0).FlatLength;
            if (away < best) (best, at) = (away, walked + length * share);
            walked += length;
            from = zone.Position;
        }
        return at;
    }
}
