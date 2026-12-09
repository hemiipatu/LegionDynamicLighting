namespace LegionLightingProfiles.Core;

/// <summary>
/// Picks the profile for the games that are running. Higher priority wins; between
/// equal priorities, the game that started most recently wins; then file order.
/// With no game running, the idle layout (a profile with no games) is used, if any.
/// </summary>
public sealed class ProfileSelector
{
    private readonly Dictionary<string, long> _firstSeen = new(StringComparer.OrdinalIgnoreCase);
    private long _tick;

    /// <param name="profiles">Profiles in file order.</param>
    /// <param name="running">Running process names, as Windows reports them (no ".exe").</param>
    public LightingProfile? Select(IReadOnlyList<LightingProfile> profiles, IEnumerable<string> running)
    {
        var runningSet = new HashSet<string>(running.Select(LightingProfile.NormaliseGame));
        _tick++;

        var watched = profiles.SelectMany(p => p.Games).ToHashSet();
        foreach (var name in watched.Where(runningSet.Contains))
            _firstSeen.TryAdd(name, _tick);
        foreach (var name in _firstSeen.Keys.Where(n => !runningSet.Contains(n) || !watched.Contains(n)).ToList())
            _firstSeen.Remove(name);

        var best = profiles
            .Select((p, order) => (p, order))
            .Where(x => !x.p.IsIdleLayout && x.p.Games.Any(runningSet.Contains))
            .OrderByDescending(x => x.p.Priority)
            .ThenByDescending(x => x.p.Games.Where(_firstSeen.ContainsKey).Max(g => _firstSeen[g]))
            .ThenBy(x => x.order)
            .Select(x => x.p)
            .FirstOrDefault();

        return best ?? profiles.FirstOrDefault(p => p.IsIdleLayout);
    }
}
