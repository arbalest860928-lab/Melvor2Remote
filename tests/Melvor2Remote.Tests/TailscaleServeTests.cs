using Melvor2Remote.Core;
using Melvor2Remote.Server;
using Xunit;

namespace Melvor2Remote.Tests;

public sealed class TailscaleServeTests : IDisposable
{
    private const string Status = """{"BackendState":"Running","Self":{"DNSName":"desktop.tail1a2b.ts.net."}}""";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "m2r-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static string Serve(string host = "desktop.tail1a2b.ts.net", string port = "443", string scheme = "HTTPS",
        string path = "/", string proxy = "http://127.0.0.1:17842") =>
        $"{{\"TCP\":{{\"{port}\":{{\"{scheme}\":true}}}},\"Web\":{{\"{host}:{port}\":{{\"Handlers\":{{\"{path}\":{{\"Proxy\":\"{proxy}\"}}}}}}}}}}";

    private static string? Find(string serve) => TailscaleServe.Parse(serve, Status).GetValueOrDefault(17842);

    [Fact]
    public void FindsTheAddressThatLeadsToThisServer()
    {
        const string url = "https://desktop.tail1a2b.ts.net/";
        Assert.Equal(url, Find(Serve()));
        Assert.Equal(url, Find(Serve(proxy: "http://localhost:17842")));
        Assert.Equal(url, Find("{\"Foreground\":{\"abc\":" + Serve() + "}}"));
        Assert.Equal("https://desktop.tail1a2b.ts.net:8443/", Find(Serve(port: "8443")));
    }

    [Fact]
    public void IgnoresAddressesThatWouldNotWork()
    {
        Assert.Null(Find("{}"));
        Assert.Null(Find(Serve(proxy: "http://127.0.0.1:3000")));        // another program
        Assert.Null(Find(Serve(host: "old-name.tail1a2b.ts.net")));      // from before the computer was renamed
        Assert.Null(Find(Serve(port: "80", scheme: "HTTP")));
        Assert.Null(Find(Serve(path: "/melvor")));
        Assert.Null(Find("""{"TCP":{"443":{"TCPForward":"127.0.0.1:17842"}}}"""));
    }

    [Theory]
    [InlineData("100.93.1.2", true)]
    [InlineData("192.168.1.10", false)] // a phone on the home network may not have Tailscale
    public async Task QrCodeUsesHttpsOnlyOnTailscale(string ip, bool https)
    {
        var config = new RemoteConfig(_dir);
        var auth = new AuthManager(config);
        using var server = new RemoteHttpServer(new MockGameBridge { Config = config }, auth, config);
        server.Start(ip, 0);
        string plain = $"http://{ip}:{server.Port}/";
        int changes = 0;
        server.StateChanged += () => changes++;
        IReadOnlyDictionary<int, string> urls =
            TailscaleServe.Parse(Serve(proxy: $"http://127.0.0.1:{server.Port}"), Status);

        Assert.Equal(plain, server.GetBaseUrl());
        await server.CheckHttpsAddressAsync(() => Task.FromResult(urls));
        await server.CheckHttpsAddressAsync(() => Task.FromResult(urls));

        string expected = https ? "https://desktop.tail1a2b.ts.net/" : plain;
        Assert.Equal(expected, server.GetBaseUrl());
        Assert.Equal($"{expected}?pair={auth.CurrentPairingCode}", server.GetPairingUrl());
        Assert.Equal(https ? 1 : 0, changes);

        // "tailscale serve" was switched off again.
        await server.CheckHttpsAddressAsync(() => Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>()));
        Assert.Equal(plain, server.GetBaseUrl());
    }
}
