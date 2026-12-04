namespace ServiceLib.Handler;

/// <summary>
/// The decisions of Saila's auto-switch (Windows port of Android's AutoSwitchManager), kept free of
/// I/O so they can be tested. The loop that runs them is v2rayN.Views.SailaAutoSwitch.
/// </summary>
public static class SailaAutoSwitchPlan
{
    public const int CheckSeconds = 10;
    public const int FailuresBeforeSwitch = 2;
    public const int ReserveRefreshTicks = 30;
    public const int MaxCandidates = 24;

    /// <summary>
    /// The other servers of the subscription, starting after the current one so a list of equal
    /// servers rotates instead of always falling back to the first.
    /// </summary>
    public static List<string> Candidates(IReadOnlyList<string> orderedIds, string current, int max = MaxCandidates)
    {
        var index = orderedIds.ToList().IndexOf(current);
        return orderedIds.Skip(index + 1)
            .Concat(orderedIds.Take(Math.Max(index, 0)))
            .Where(id => id != current)
            .Distinct()
            .Take(max)
            .ToList();
    }

    /// <summary>The lowest-ping working server, or null when none answered.</summary>
    public static string? PickBest(IReadOnlyDictionary<string, int> delays) =>
        delays.Where(d => d.Value > 0).OrderBy(d => d.Value).Select(d => d.Key).FirstOrDefault();
}
