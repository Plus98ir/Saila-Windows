namespace ServiceLib.Handler;

/// <summary>
/// Saila operator reports (the Windows side of Android's SailaReporter): real-ping results of
/// subscription servers, with the ISP they ran on, sent to the subscription's panel
/// (POST &lt;sub url&gt;/report) at most every 10 minutes. Results name a config only by where it
/// connects, never by its id, password or keys. The queue lives in guiConfigs/saila_reports.json.
/// </summary>
public sealed class SailaReporter
{
    public sealed record Network(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("asn")] int Asn = 0,
        [property: JsonPropertyName("isp")] string Isp = "",
        [property: JsonPropertyName("country")] string Country = "");

    public sealed record TestResult(
        [property: JsonPropertyName("t")] long T,
        [property: JsonPropertyName("proto")] string Proto,
        [property: JsonPropertyName("address")] string Address,
        [property: JsonPropertyName("port")] int Port,
        [property: JsonPropertyName("network")] string Network,
        [property: JsonPropertyName("sni")] string Sni,
        [property: JsonPropertyName("host")] string Host,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("ms")] int Ms,
        [property: JsonPropertyName("reason")] string Reason);

    public sealed record Entry(string Sub, Network Net, TestResult R);

    private sealed record Batch(
        [property: JsonPropertyName("app")] string App,
        [property: JsonPropertyName("platform")] string Platform,
        [property: JsonPropertyName("network")] Network Network,
        [property: JsonPropertyName("results")] List<TestResult> Results);

    private sealed class QueueFile
    {
        public List<Entry> Results { get; set; } = [];
        public long LastSent { get; set; }
        public Dictionary<string, long> NoPanel { get; set; } = [];
        public Network? Isp { get; set; }
        public long IspAt { get; set; }
    }

    private const string Tag = "SailaReporter";
    private const int MaxQueue = 1000;
    private const int MaxBatch = 200;
    private const long MaxAgeMs = 6L * 24 * 3600 * 1000;
    private const long SendEveryMs = 10L * 60 * 1000;
    private const long FirstSendDelayMs = 60_000;
    private const long NoPanelPauseMs = 24L * 3600 * 1000;
    private const long IspCacheMs = 30L * 60 * 1000;
    private const long MaxBackoffMs = 3L * 3600 * 1000;

    private static readonly Lazy<SailaReporter> _instance = new(() => new SailaReporter());
    public static SailaReporter Instance => _instance.Value;

    private readonly object _lock = new();
    private QueueFile? _file;
    private int _sending;

    private static string FilePath => Utils.GetConfigPath("saila_reports.json");

    public static bool IsEnabled(Config config) => config.UiItem.SailaReports;

    /// <summary>Turning reports off also drops what is still queued.</summary>
    public void SetEnabled(Config config, bool on)
    {
        config.UiItem.SailaReports = on;
        if (!on)
        {
            lock (_lock)
            {
                _file = new QueueFile();
                Save();
            }
        }
    }

    /// <summary>Sends what an earlier run left queued.</summary>
    public void Start(Config config)
    {
        bool any;
        lock (_lock)
        {
            any = Load().Results.Count > 0;
        }
        if (any && IsEnabled(config))
        {
            KickSend(config);
        }
    }

    /// <summary>
    /// Queues one test round (profile, delay: &gt; 0 ok, &lt; 0 failed, 0 not tested). A round where
    /// nothing worked is dropped: then the PC was most likely offline, not the configs dead.
    /// </summary>
    public async Task RecordRound(Config config, List<(ProfileItem Profile, int Delay)> results)
    {
        try
        {
            if (!IsEnabled(config) || !ShouldRecordRound(results.Select(r => r.Delay).ToList()))
            {
                return;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var net = await CurrentNetwork(config, now);
            var queued = 0;
            lock (_lock)
            {
                var file = Load();
                foreach (var (profile, delay) in results)
                {
                    if (Paused(file, profile.Subid, now) || ToResult(profile, delay, now) is not { } result)
                    {
                        continue;
                    }
                    file.Results.Add(new Entry(profile.Subid, net, result));
                    queued++;
                }
                if (file.Results.Count > MaxQueue)
                {
                    file.Results.RemoveRange(0, file.Results.Count - MaxQueue);
                }
                Save();
            }
            if (queued > 0)
            {
                Logging.SaveLog($"{Tag}: queued {queued} results ({net.Type} AS{net.Asn})");
                KickSend(config);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"{Tag}: queueing a test round failed", ex);
        }
    }

    public static bool ShouldRecordRound(List<int> delays) => delays.Any(d => d > 0);

    public static TestResult? ToResult(ProfileItem profile, int delay, long now)
    {
        if (delay == 0 || profile.Subid.IsNullOrEmpty() || ProtocolName(profile.ConfigType) is not { } proto)
        {
            return null;
        }
        var address = profile.Address?.Trim() ?? "";
        if (address.Length == 0 || profile.Port <= 0)
        {
            return null;
        }
        var network = profile.Network?.Trim() ?? "";
        var transport = profile.GetTransportExtra();
        var path = network == "grpc" ? transport.GrpcServiceName : transport.Path;
        return new TestResult(
            now,
            proto,
            address,
            profile.Port,
            network,
            profile.Sni?.Trim() ?? "",
            (network == "grpc" ? transport.GrpcAuthority : transport.Host)?.Trim() ?? "",
            path?.Trim() ?? "",
            delay > 0,
            Math.Max(delay, 0),
            delay > 0 ? "" : "fail");
    }

    public static string? ProtocolName(EConfigType type) => type switch
    {
        EConfigType.VMess => "vmess",
        EConfigType.VLESS => "vless",
        EConfigType.Trojan => "trojan",
        EConfigType.Shadowsocks => "shadowsocks",
        EConfigType.WireGuard => "wireguard",
        EConfigType.Hysteria2 => "hysteria2",
        EConfigType.TUIC => "tuic",
        EConfigType.SOCKS => "socks",
        EConfigType.HTTP => "http",
        _ => null,
    };

    /// <summary>&lt;sub url without query or fragment&gt;/report, or null when the link has no sub id path.</summary>
    public static string? ReportUrl(string? subUrl)
    {
        if (!Uri.TryCreate(subUrl?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }
        var path = uri.AbsolutePath.TrimEnd('/');
        return path.Length == 0 ? null : $"{uri.Scheme}://{uri.Authority}{path}/report";
    }

    private static bool Paused(QueueFile file, string sub, long now) =>
        file.NoPanel.TryGetValue(sub, out var since) && now - since < NoPanelPauseMs;

    /// <summary>
    /// The ISP of this PC's own connection. While any tunnel is up (Saila's own TUN, another VPN,
    /// WARP) our lookup would leave through it and see the tunnel's ISP (seen: Cloudflare AS13335),
    /// so only the last lookup made without a tunnel is used.
    /// </summary>
    private async Task<Network> CurrentNetwork(Config config, long now)
    {
        Network? cached;
        long cachedAt;
        lock (_lock)
        {
            cached = Load().Isp;
            cachedAt = Load().IspAt;
        }
        if (config.TunModeItem.EnableTun || TunnelUp() || (cached != null && now - cachedAt < IspCacheMs))
        {
            return cached ?? new Network("pc");
        }
        var looked = await LookupIsp();
        if (looked == null)
        {
            return cached ?? new Network("pc");
        }
        lock (_lock)
        {
            Load().Isp = looked;
            Load().IspAt = now;
        }
        return looked;
    }

    private static readonly string[] _tunnelNames = ["wintun", "wireguard", "tap-", "tun", "warp", "openvpn", "vpn"];

    // Windows' own IPv6 transition tunnels are up on many PCs and carry no VPN traffic.
    private static readonly string[] _systemTunnels = ["teredo", "isatap", "6to4", "ip-https"];

    public static bool IsTunnelAdapter(string description, string name) =>
        !_systemTunnels.Any(t => description.Contains(t, StringComparison.OrdinalIgnoreCase))
        && _tunnelNames.Any(t => description.Contains(t, StringComparison.OrdinalIgnoreCase)
            || name.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static bool TunnelUp()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && IsTunnelAdapter(n.Description, n.Name));
        }
        catch
        {
            return true;
        }
    }

    private static async Task<Network?> LookupIsp()
    {
        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(6) };
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://ipwho.is/?fields=success,country_code,connection"));
            var root = doc.RootElement;
            if (!root.TryGetProperty("success", out var ok) || !ok.GetBoolean() || !root.TryGetProperty("connection", out var conn))
            {
                return null;
            }
            var isp = conn.TryGetProperty("isp", out var i) ? i.GetString() ?? "" : "";
            return new Network(
                "pc",
                conn.TryGetProperty("asn", out var a) && a.TryGetInt32(out var asn) ? asn : 0,
                isp.Length > 128 ? isp[..128] : isp,
                root.TryGetProperty("country_code", out var c) ? c.GetString() ?? "" : "");
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"{Tag}: ISP lookup failed: {ex.GetType().Name}");
            return null;
        }
    }

    private void KickSend(Config config)
    {
        if (Interlocked.CompareExchange(ref _sending, 1, 0) != 0)
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await SendLoop(config);
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"{Tag}: send loop failed", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _sending, 0);
            }
        });
    }

    private async Task SendLoop(Config config)
    {
        var backoff = SendEveryMs;
        var wait = FirstSendDelayMs;
        while (true)
        {
            long lastSent;
            lock (_lock)
            {
                lastSent = Load().LastSent;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(wait, lastSent + SendEveryMs - now)));
            if (!IsEnabled(config))
            {
                return;
            }
            var allDone = await SendQueued();
            lock (_lock)
            {
                if (Load().Results.Count == 0)
                {
                    return;
                }
            }
            wait = allDone ? SendEveryMs : backoff;
            backoff = allDone ? SendEveryMs : Math.Min(backoff * 2, MaxBackoffMs);
        }
    }

    /// <summary>Sends every queued result; false when some must be tried again later.</summary>
    private async Task<bool> SendQueued()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        List<Entry> entries;
        lock (_lock)
        {
            var file = Load();
            file.Results.RemoveAll(e => now - e.R.T > MaxAgeMs);
            file.LastSent = now;
            entries = [.. file.Results];
            Save();
        }

        var allDone = true;
        foreach (var group in entries.GroupBy(e => e.Sub))
        {
            var sent = new List<Entry>();
            var url = ReportUrl((await AppManager.Instance.GetSubItem(group.Key))?.Url);
            if (url == null)
            {
                sent.AddRange(group);
            }
            else
            {
                var (done, drop) = await SendSubscription(url, group.Key, [.. group], now);
                sent.AddRange(drop);
                allDone &= done;
            }
            lock (_lock)
            {
                Load().Results.RemoveAll(sent.Contains);
                Save();
            }
        }
        return allDone;
    }

    private async Task<(bool Done, List<Entry> Drop)> SendSubscription(string url, string sub, List<Entry> items, long now)
    {
        var drop = new List<Entry>();
        var done = true;
        foreach (var byNet in items.GroupBy(e => e.Net))
        {
            foreach (var chunk in byNet.Chunk(MaxBatch))
            {
                var body = JsonUtils.Serialize(new Batch(Utils.GetVersionInfo(), "windows", byNet.Key, [.. chunk.Select(e => e.R)]), false);
                var code = await Post(url, body, null);
                if (code < 0)
                {
                    code = await Post(url, body, new WebProxy($"socks5://{Global.Loopback}:{AppManager.Instance.GetLocalPort(EInboundProtocol.socks)}"));
                }
                Logging.SaveLog($"{Tag}: sent {chunk.Length} results for sub {sub}: HTTP {code}");
                switch (code)
                {
                    case 200 or 204 or 400 or 413:
                        drop.AddRange(chunk);
                        break;

                    case 404:
                        // Not a Saila panel (or the sub is gone): stop sending to it for a day.
                        lock (_lock)
                        {
                            Load().NoPanel[sub] = now;
                        }
                        return (true, items);

                    default:
                        done = false;
                        break;
                }
            }
        }
        return (done, drop);
    }

    private static async Task<int> Post(string url, string json, IWebProxy? proxy)
    {
        try
        {
            var handler = proxy == null ? new HttpClientHandler { UseProxy = false } : new HttpClientHandler { Proxy = proxy, UseProxy = true };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"Saila/{Utils.GetVersionInfo()}");
            using var resp = await http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
            return (int)resp.StatusCode;
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"{Tag}: post failed ({(proxy == null ? "direct" : "proxy")}): {ex.GetType().Name}");
            return -1;
        }
    }

    // Callers hold _lock.
    private QueueFile Load()
    {
        if (_file != null)
        {
            return _file;
        }
        try
        {
            _file = File.Exists(FilePath) ? JsonUtils.Deserialize<QueueFile>(File.ReadAllText(FilePath)) : null;
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"{Tag}: reading the queue failed", ex);
        }
        return _file ??= new QueueFile();
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonUtils.Serialize(_file ?? new QueueFile(), false));
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"{Tag}: saving the queue failed", ex);
        }
    }
}
