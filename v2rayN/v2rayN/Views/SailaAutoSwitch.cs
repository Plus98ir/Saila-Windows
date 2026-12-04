using System.Collections.Concurrent;
using System.Net;
using System.Windows;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Resx;
using ServiceLib.Services;

namespace v2rayN.Views;

/// <summary>
/// Saila auto-switch, as on Android: while connected, the current server is checked through the
/// local port every 10 s. While it works, an automatic reserve is kept: the lowest-ping working
/// server of the same subscription, refreshed every 5 minutes. After two failed checks in a row
/// Saila switches to the reserve, or else to the best server that works now; if none works (no
/// internet at all) it stays put.
/// </summary>
public static class SailaAutoSwitch
{
    private const string Tag = "SailaAutoSwitch";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(8);

    private static int _started;
    private static string? _autoReserve;

    private static Config Config => AppManager.Instance.Config;

    public static bool IsEnabled => Config.UiItem.SailaAutoSwitch;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _ = Task.Run(LoopAsync);
        }
    }

    private static async Task LoopAsync()
    {
        var failures = 0;
        var tick = 0;
        string? lastServer = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(SailaAutoSwitchPlan.CheckSeconds));
        while (await timer.WaitForNextTickAsync())
        {
            try
            {
                var current = Config.IndexId;
                if (current != lastServer)
                {
                    // The user (or we) picked another server: start over for it.
                    lastServer = current;
                    failures = 0;
                    tick = 0;
                    _autoReserve = null;
                }
                if (!IsEnabled || !SailaConnection.IsConnected || current.IsNullOrEmpty())
                {
                    failures = 0;
                    continue;
                }

                var ok = await CheckCurrentAsync() > 0;
                failures = ok ? 0 : failures + 1;
                if (ok)
                {
                    if (tick++ % SailaAutoSwitchPlan.ReserveRefreshTicks == 0)
                    {
                        _autoReserve = await FindHealthyAsync(current);
                    }
                    continue;
                }
                if (failures < SailaAutoSwitchPlan.FailuresBeforeSwitch)
                {
                    continue;
                }
                failures = 0;

                var reserve = _autoReserve;
                var best = reserve != null && reserve != current
                    && (await TestAsync([reserve])).GetValueOrDefault(reserve) > 0
                    ? reserve
                    : await FindHealthyAsync(current);
                if (best == null || !SailaConnection.IsConnected || Config.IndexId != current)
                {
                    continue;
                }
                await SwitchToAsync(best);
                _autoReserve = null;
                tick = 0;
                lastServer = best;
            }
            catch (Exception ex)
            {
                Logging.SaveLog(Tag, ex);
            }
        }
    }

    /// <summary>Real delay of the running connection through Saila's local port; -1 when it fails.</summary>
    private static Task<int> CheckCurrentAsync()
    {
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        return ConnectionHandler.GetRealPingTime(new WebProxy($"socks5://{Global.Loopback}:{port}"), default, CheckTimeout);
    }

    /// <summary>Real-delay test of the other servers of the current subscription; lowest ping wins.</summary>
    private static async Task<string?> FindHealthyAsync(string current)
    {
        var item = await AppManager.Instance.GetProfileItem(current);
        if (item == null || item.Subid.IsNullOrEmpty())
        {
            return null;
        }
        var ordered = (await AppManager.Instance.ProfileItems(item.Subid) ?? [])
            .OrderBy(p => ProfileExManager.Instance.GetSort(p.IndexId))
            .Select(p => p.IndexId)
            .ToList();
        var candidates = SailaAutoSwitchPlan.Candidates(ordered, current);
        return candidates.Count == 0 ? null : SailaAutoSwitchPlan.PickBest(await TestAsync(candidates));
    }

    /// <summary>Real ping of the given servers in their own test cores (the running one is not touched).</summary>
    private static async Task<IReadOnlyDictionary<string, int>> TestAsync(List<string> ids)
    {
        // A test the user started uses the same test ports; wait for the next round instead.
        if (SpeedtestService.ActiveRuns > 0)
        {
            return new Dictionary<string, int>();
        }
        var items = new List<ProfileItem>();
        foreach (var id in ids)
        {
            if (await AppManager.Instance.GetProfileItem(id) is { } p)
            {
                items.Add(p);
            }
        }
        var delays = new ConcurrentDictionary<string, int>();
        var service = new SpeedtestService(Config, result =>
        {
            if (result.IndexId.IsNotEmpty() && int.TryParse(result.Delay, out var ms))
            {
                delays[result.IndexId!] = ms;
            }
            return Task.CompletedTask;
        });
        await service.RunLoop(ESpeedActionType.Realping, items);
        return delays;
    }

    private static async Task SwitchToAsync(string indexId)
    {
        var name = (await AppManager.Instance.GetProfileItem(indexId))?.Remarks ?? "";
        Logging.SaveLog($"{Tag}: current server failed twice, switching to {name}");
        await Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            if (Application.Current.MainWindow is not MainWindow mw || mw.ViewModel?.ProfilesViewModel == null)
            {
                return;
            }
            // The same path as a click on a server row: select, reload the core, refresh Home.
            await mw.ViewModel.ProfilesViewModel.SetDefaultServer(indexId);
            await mw.viewHome.RefreshServerInfoAsync();
            mw.viewServers.MarkActive(indexId);
            NoticeManager.Instance.Enqueue(string.Format(ResUI.saila_switched_to, name));
        }).Task.Unwrap();
    }
}
