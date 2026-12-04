namespace ServiceLib.Tests.Handler;

public class SailaReporterTests
{
    private static ProfileItem WsProfile()
    {
        var p = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Subid = "sub-1",
            Address = " 104.24.80.134 ",
            Port = 443,
            Network = "ws",
            Sni = "ui.ggcore.ir",
            Password = "11111111-2222-4333-8444-555555555555",
        };
        p.SetTransportExtra(new TransportExtraItem { Host = "ui.ggcore.ir", Path = "/developerbackend" });
        return p;
    }

    [Test]
    public async Task ToResult_NamesTheConfigByWhereItConnects_NeverByItsId()
    {
        var r = SailaReporter.ToResult(WsProfile(), 312, 1000);

        await r.Should().BeEqualTo(new SailaReporter.TestResult(1000, "vless", "104.24.80.134", 443, "ws",
            "ui.ggcore.ir", "ui.ggcore.ir", "/developerbackend", true, 312, ""));
        await JsonUtils.Serialize(r).Contains("11111111").Should().BeFalse();
    }

    [Test]
    public async Task ToResult_Grpc_ReportsItsServiceNameAsThePath()
    {
        var p = WsProfile();
        p.Network = "grpc";
        p.SetTransportExtra(new TransportExtraItem { GrpcServiceName = "grpc-svc" });

        await SailaReporter.ToResult(p, 100, 1)!.Path.Should().BeEqualTo("grpc-svc");
    }

    [Test]
    public async Task ToResult_FailedTest_IsFailWithNoLatency()
    {
        var r = SailaReporter.ToResult(WsProfile(), -1, 1000)!;

        await r.Ok.Should().BeFalse();
        await r.Ms.Should().BeEqualTo(0);
        await r.Reason.Should().BeEqualTo("fail");
    }

    [Test]
    public async Task ToResult_UntestedLocalOrBroken_IsNotReported()
    {
        var noSub = WsProfile();
        noSub.Subid = "";
        var noAddress = WsProfile();
        noAddress.Address = " ";
        var custom = WsProfile();
        custom.ConfigType = EConfigType.Custom;

        await SailaReporter.ToResult(WsProfile(), 0, 1).Should().BeNull();
        await SailaReporter.ToResult(noSub, 100, 1).Should().BeNull();
        await SailaReporter.ToResult(noAddress, 100, 1).Should().BeNull();
        await SailaReporter.ToResult(custom, 100, 1).Should().BeNull();
    }

    [Test]
    public async Task IsTunnelAdapter_SeesVpnAdaptersButNotTheRealNetwork()
    {
        await SailaReporter.IsTunnelAdapter("Wintun Tunnel", "xray_tun").Should().BeTrue();
        await SailaReporter.IsTunnelAdapter("WireGuard Tunnel", "wg0").Should().BeTrue();
        await SailaReporter.IsTunnelAdapter("TAP-Windows Adapter V9", "OpenVPN").Should().BeTrue();
        await SailaReporter.IsTunnelAdapter("Cloudflare WARP Interface Tunnel", "CloudflareWARP").Should().BeTrue();
        await SailaReporter.IsTunnelAdapter("Realtek Gaming 2.5GbE Family Controller", "Ethernet").Should().BeFalse();
        await SailaReporter.IsTunnelAdapter("Intel(R) Wi-Fi 6 AX201 160MHz", "Wi-Fi").Should().BeFalse();
        await SailaReporter.IsTunnelAdapter("Teredo Tunneling Pseudo-Interface", "Teredo Tunneling Pseudo-Interface").Should().BeFalse();
        await SailaReporter.IsTunnelAdapter("Microsoft IP-HTTPS Platform Adapter", "iphttpsinterface").Should().BeFalse();
    }

    [Test]
    public async Task ShouldRecordRound_DropsRoundsWhereNothingWorked()
    {
        await SailaReporter.ShouldRecordRound([-1, -1]).Should().BeFalse();
        await SailaReporter.ShouldRecordRound([]).Should().BeFalse();
        await SailaReporter.ShouldRecordRound([-1, 250]).Should().BeTrue();
    }

    [Test]
    public async Task ReportUrl_IsTheSubLinkPlusReport_WithoutQueryOrFragment()
    {
        await SailaReporter.ReportUrl("https://sub.example.com:2096/sub/abc123?format=json#My%20sub").Should()
            .BeEqualTo("https://sub.example.com:2096/sub/abc123/report");
        await SailaReporter.ReportUrl(" https://sub.example.com/json/abc123/ ").Should()
            .BeEqualTo("https://sub.example.com/json/abc123/report");
        await SailaReporter.ReportUrl("https://sub.example.com").Should().BeNull();
        await SailaReporter.ReportUrl("ftp://sub.example.com/sub/abc").Should().BeNull();
        await SailaReporter.ReportUrl(null).Should().BeNull();
    }
}
