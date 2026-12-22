using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Shelf.Api.Tests;

// Forwarded headers from an address that isn't trusted are ignored; an admin whose own visit that happens to is told,
// with the address to trust. No one else's visit can put anything in front of them.
public sealed class ProxyCheckTests(ShelfApiFactory factory) : IClassFixture<ShelfApiFactory>
{
    private const string Named = "Reverse proxy";
    private const string Banner = "Shelf is ignoring your proxy";

    [Fact]
    public async Task With_proxies_not_trusted_an_admin_is_told_what_to_set()
    {
        await using var shelf = Shelf(behindProxy: false, known: null);
        var admin = await SignInAsync(shelf, "Tenar");
        var health = await PageAsync(admin, "/admin/health", "172.18.0.5");
        Assert.Contains("set Hosting:BehindProxy to true and Hosting:KnownProxies to 172.18.0.5", health);
        Assert.Contains("server.html#which-address-to-trust", health);
        Assert.Contains(Banner, await PageAsync(admin, "/admin", "172.18.0.5"));
        Assert.DoesNotContain(Banner, await PageAsync(admin, "/library", "172.18.0.5"));

        // Opened without a proxy, or through one that says it was plain HTTP, there is nothing to tell.
        Assert.DoesNotContain(Named, await PageAsync(admin, "/admin/health", "172.18.0.5", proto: null));
        Assert.DoesNotContain(Named, await PageAsync(admin, "/admin/health", "172.18.0.5", proto: "http"));
    }

    [Theory]
    [InlineData("172.18.0.1", "172.18.0.1")]
    [InlineData("::ffff:172.18.0.1", "172.18.0.1")]
    [InlineData("fd00::7", "fd00::7")]
    public async Task A_proxy_at_an_address_not_listed_is_named(string peer, string shown)
    {
        await using var shelf = Shelf(behindProxy: true, known: "172.18.0.5");
        var admin = await SignInAsync(shelf, "Tenar");
        Assert.Contains($"This visit reached Shelf from {shown}, which isn't in Hosting:KnownProxies.", await PageAsync(admin, "/admin/health", peer));
    }

    [Theory]
    [InlineData("172.16.0.0/12", "172.30.0.9", "203.0.113.9")]
    [InlineData("172.16.0.0/12", "::ffff:172.30.0.9", "203.0.113.9")]
    // Another proxy in front of it, as Cloudflare is, leaves an address over; that isn't one being ignored.
    [InlineData("172.30.0.9", "172.30.0.9", "203.0.113.9, 198.51.100.4")]
    [InlineData(null, "172.30.0.9", "203.0.113.9")]
    public async Task A_trusted_proxy_is_believed_and_nothing_is_said(string? known, string peer, string forwardedFor)
    {
        await using var shelf = Shelf(behindProxy: true, known);
        var admin = await SignInAsync(shelf, "Tenar");
        // Sent back to sign in at the https address: the proxy was believed.
        using var stranger = shelf.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var asked = Request("/", peer, "https", forwardedFor);
        Assert.StartsWith("https://", (await stranger.SendAsync(asked)).Headers.Location!.ToString());
        Assert.DoesNotContain(Named, await PageAsync(admin, "/admin/health", peer, forwardedFor: forwardedFor));

        // Someone sending the header straight to Shelf's port changes nothing the admin sees through the proxy.
        if (known is not null)
        {
            using var forged = Request("/signin", "192.168.1.66", "https", "203.0.113.9");
            await stranger.SendAsync(forged);
            Assert.DoesNotContain(Named, await PageAsync(admin, "/admin/health", peer, forwardedFor: forwardedFor));
            Assert.DoesNotContain(Banner, await PageAsync(admin, "/admin", peer, forwardedFor: forwardedFor));
        }
    }

    [Fact]
    public async Task Only_an_admin_is_told()
    {
        await factory.SignUpAsync("Proxy Reader");
        await using var shelf = Shelf(behindProxy: true, known: "172.18.0.5");
        var reader = await SignInAsync(shelf, "Proxy Reader");
        foreach (var page in new[] { "/admin/health", "/admin", "/" })
        {
            var html = await PageAsync(reader, page, "172.18.0.1");
            Assert.DoesNotContain("172.18.0.1", html);
            Assert.DoesNotContain(Banner, html);
        }
    }

    [Fact]
    public async Task The_log_names_each_address_once_and_only_so_many()
    {
        var log = new Lines();
        await using var shelf = Shelf(behindProxy: true, known: "172.18.0.5", log);
        using var client = shelf.CreateClient();
        for (var n = 0; n < ProxyCheck.MaxLogged + 5; n++)
        {
            for (var twice = 0; twice < 2; twice++)
            {
                using var request = Request("/alive", $"10.0.0.{n + 1}", "https", "forged\"<b>");
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
            }
        }

        Assert.Equal(ProxyCheck.MaxLogged, log.Written.Count);
        Assert.Single(log.Written, line => line.Contains("10.0.0.1 ", StringComparison.Ordinal));
        Assert.All(log.Written, line => Assert.DoesNotContain("forged", line));
    }

    private WebApplicationFactory<Program> Shelf(bool behindProxy, string? known, Lines? log = null) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Hosting:BehindProxy", behindProxy ? "true" : "false").UseSetting("Hosting:KnownProxies", known ?? "");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, Peers>();
            if (log is not null)
            {
                services.AddSingleton<ILoggerProvider>(log);
            }
        });
    });

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> shelf, string name)
    {
        var client = shelf.CreateClient();
        var answer = await ShelfApiFactory.PostFormAsync(client, "/signin", "/account/signin", new() { ["name"] = ShelfApiFactory.EmailOf(name), ["password"] = ShelfApiFactory.Password });
        Assert.Equal("/", answer.RequestMessage?.RequestUri?.AbsolutePath);
        return client;
    }

    private static HttpRequestMessage Request(string page, string peer, string? proto, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, page);
        request.Headers.Add(Peers.Header, peer);
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        if (proto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", proto);
        }

        return request;
    }

    private static async Task<string> PageAsync(HttpClient client, string page, string peer, string? proto = "https", string forwardedFor = "203.0.113.9")
    {
        using var request = Request(page, peer, proto, forwardedFor);
        var answer = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(page, answer.RequestMessage!.RequestUri!.AbsolutePath);
        return WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
    }

    // A test's requests come from no address; this gives each the one it asks for, before anything of Shelf's sees it.
    private sealed class Peers : IStartupFilter
    {
        public const string Header = "Test-Peer";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, go) =>
            {
                if (context.Request.Headers.TryGetValue(Header, out var peer))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(peer.ToString());
                }

                await go();
            });
            next(app);
        };
    }

    // What the proxy check writes to the log.
    private sealed class Lines : ILoggerProvider, ILogger
    {
        public List<string> Written { get; } = [];

        public ILogger CreateLogger(string categoryName) => categoryName == "Shelf.Proxy" ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Written)
            {
                Written.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }
}
