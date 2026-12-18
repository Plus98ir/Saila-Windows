namespace ServiceLib.Tests.Helper;

public class HwidHelperTests
{
    [Test]
    public async Task BuildHeaders_ShouldPopulateStandardHwidHeaders()
    {
        var headers = HwidHelper.BuildHeaders();

        await headers.ContainsKey("x-hwid").Should().BeTrue();
        await string.IsNullOrWhiteSpace(headers["x-hwid"]).Should().BeFalse();
        await headers.ContainsKey("x-device-os").Should().BeTrue();
        await headers.ContainsKey("x-ver-os").Should().BeTrue();
    }

    [Test]
    public async Task ApplyDefaults_ShouldNotOverwriteCustomHeaders()
    {
        var custom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-HWID"] = "custom-id-123"
        };

        HwidHelper.ApplyDefaults(custom);

        await custom["x-hwid"].Should().BeEqualTo("custom-id-123");
        await custom.ContainsKey("x-device-os").Should().BeTrue();
    }

    [Test]
    public async Task SanitizeHeaderValue_ShouldStripControlAndNonAsciiChars()
    {
        await HwidHelper.SanitizeHeaderValue("  PC\tName\n123  ").Should().BeEqualTo("PCName123");
        await HwidHelper.SanitizeHeaderValue("Sadeq صادق").Should().BeEqualTo("Sadeq");
    }
}
