namespace LegionLightingProfiles.Core;

/// <summary>
/// Picks the profile for the game in focus. A game's profile shows only while that game's
/// window is in focus; switching to another window shows the idle layout (a profile with no
/// games), if there is one. When several profiles list the focused game, the higher priority
/// wins, then file order.
/// </summary>
public static class ProfileSelector
{
    /// <param name="profiles">Profiles in file order.</param>
    /// <param name="focused">The process name of the window in focus, as Windows reports it (no ".exe"), or null.</param>
    public static LightingProfile? Select(IReadOnlyList<LightingProfile> profiles, string? focused)
    {
        if (!string.IsNullOrWhiteSpace(focused))
        {
            var game = LightingProfile.NormaliseGame(focused);
            var best = profiles
                .Select((p, order) => (p, order))
                .Where(x => !x.p.IsIdleLayout && x.p.Games.Contains(game))
                .OrderByDescending(x => x.p.Priority)
                .ThenBy(x => x.order)
                .Select(x => x.p)
                .FirstOrDefault();
            if (best is not null)
                return best;
        }
        return profiles.FirstOrDefault(p => p.IsIdleLayout);
    }
}
