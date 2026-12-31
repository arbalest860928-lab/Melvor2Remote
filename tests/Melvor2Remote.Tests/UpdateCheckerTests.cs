using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Melvor2Remote.Core;
using Melvor2Remote.Server;
using Xunit;

namespace Melvor2Remote.Tests;

public class UpdateCheckerTests
{
    private static string Releases(params string[] tags) => JsonSerializer.Serialize(
        tags.Select(t => new { tag_name = t.TrimEnd('d', 'p'), draft = t.EndsWith('d'), prerelease = t.EndsWith('p') }));

    [Theory]
    [InlineData("1.3.1", "v1.3.1,v1.3.0", null)] // Up to date.
    [InlineData("1.3.1", "v1.4.0,v1.3.1", null)] // Only a regular update.
    [InlineData("1.3.1", "v1.3.2,v1.3.1", "1.3.2 1.3.2")]
    [InlineData("1.3.1", "v1.4.0,v1.3.2,v1.3.1", "1.3.2 1.4.0")] // Urgent one skipped on the way to a regular one.
    [InlineData("1.3.1", "v1.3.2,v1.5.0,v1.4.1", "1.4.1 1.5.0")] // Order of the list does not matter.
    [InlineData("1.4.0", "v1.3.2,v1.4.0", null)] // Fix for an older line.
    [InlineData("1.3.9", "v1.3.10", "1.3.10 1.3.10")]
    [InlineData("1.3.1", "v1.3.2d,v1.3.3p", null)]
    [InlineData("1.3.1", "nightly,v1.3.2-beta,v1.3,v1.3.2.1", null)]
    [InlineData("1.3.1", "", null)]
    public void FindUrgent_LooksAtEveryNewerRelease(string current, string tags, string? expected)
    {
        var found = UpdateChecker.FindUrgent(Version.Parse(current), Releases(tags.Split(',', StringSplitOptions.RemoveEmptyEntries)));
        Assert.Equal(expected, found == null ? null : $"{found.Fix} {found.Latest}");
        if (found != null) Assert.EndsWith($"/releases/tag/v{found.Latest}", found.Url);
    }

    [Fact]
    public async Task Check_IsSilentOnFailure_KeepsWhatItKnew_AndReportsAChangeOnce()
    {
        Func<string> answer = () => throw new HttpRequestException("offline");
        var log = new List<string>();
        int changes = 0;
        using var checker = new UpdateChecker("1.3.1", log.Add, _ => Task.FromResult(answer()));
        checker.Changed += () => changes++;

        Assert.False(await checker.CheckAsync());
        answer = () => "<html>not json</html>";
        Assert.False(await checker.CheckAsync());
        answer = () => """{ "message": "rate limited" }""";
        Assert.False(await checker.CheckAsync());
        Assert.Null(checker.Available);
        Assert.Empty(log);

        answer = () => Releases("v1.3.2");
        Assert.True(await checker.CheckAsync());
        Assert.True(await checker.CheckAsync());
        answer = () => throw new TaskCanceledException("timeout");
        Assert.False(await checker.CheckAsync());
        Assert.Equal(new Version(1, 3, 2), checker.Available?.Fix);
        Assert.Equal((1, 1), (changes, log.Count));

        answer = () => Releases("v1.3.1"); // Release withdrawn.
        Assert.True(await checker.CheckAsync());
        Assert.Null(checker.Available);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Snapshot_ShowsTheUrgentUpdateFirst_OnEveryLevel(int level)
    {
        string dir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new RemoteConfig(dir);
            config.Update(c => c.ExtraContentLevel = level);
            var auth = new AuthManager(config);
            using var updates = new UpdateChecker("1.3.1", fetch: _ => Task.FromResult(Releases("v1.3.2")));
            using var server = new RemoteHttpServer(new MockGameBridge { Config = config }, auth, config, updates: updates);
            server.Start("127.0.0.1", 0);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.ExchangePairingCode(auth.CurrentPairingCode, "Test"));

            async Task<AlertDto> First() => (await http.GetFromJsonAsync<RemoteSnapshot>("/api/snapshot", RemoteJson.Options))!.Alerts[0];
            Assert.DoesNotContain("urgent_update", (await First()).Id);
            await updates.CheckAsync();
            var alert = await First();
            Assert.Equal(("urgent_update_1.3.2", "danger"), (alert.Id, alert.Severity));
            Assert.EndsWith("/releases/tag/v1.3.2", alert.Url);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
