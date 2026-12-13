using System.Net;

namespace Lapillos.Tests;

/// <summary>Settings the server won't start without, so that a forgotten one stops a deploy rather than runs it open.</summary>
public class StartupCheckTests
{
    [Theory]
    [InlineData("*", "AllowedHosts includes \"*\"")]
    [InlineData("lapillos.example.com;*", "AllowedHosts includes \"*\"")]
    [InlineData("", "AllowedHosts is not set")]
    [InlineData(" ; ", "AllowedHosts is not set")]
    public async Task In_production_the_server_answers_only_named_addresses(string hosts, string message)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync($"--AllowedHosts={hosts}"));

        Assert.Contains(message, refused.Message);
    }

    [Fact]
    public async Task Any_address_may_be_allowed_on_purpose()
    {
        await using var app = await RunningApp.StartAsync("--AllowedHosts", "*", "--AllowAnyHost", "true");

        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Fact]
    public async Task In_development_any_address_will_do()
    {
        await using var app = await RunningApp.StartAsync("--environment", "Development", "--AllowedHosts", "*");

        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Fact]
    public async Task Every_setting_to_fix_is_named_at_once()
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() =>
            RunningApp.StartAsync("--AllowedHosts", "*", "--SignIn:Mode", "Access"));

        Assert.Contains("AllowedHosts includes", refused.Message);
        Assert.Contains("SignIn:PublicUrl", refused.Message);
        Assert.Contains("Access:TeamDomain is not set", refused.Message);
        Assert.Contains("Access:Audience is not set", refused.Message);
        Assert.StartsWith("Lapillos won't start until these settings are fixed:", refused.Message);
    }

    [Fact]
    public async Task Nothing_is_written_to_disk_before_the_settings_are_checked()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"lapillos-unstarted-{Guid.NewGuid()}");

        await Assert.ThrowsAsync<SettingsException>(() =>
            RunningApp.StartAsync("--AllowedHosts", "*", "--Database:Path", Path.Combine(folder, "lapillos.db")));

        Assert.False(Directory.Exists(folder));
    }
}
