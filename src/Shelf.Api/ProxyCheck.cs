using System.Collections.Concurrent;
using System.Net;

namespace Shelf.Api;

// A request a proxy says came over HTTPS, where Shelf took no notice: the address it reached Shelf from, and whether
// proxies are trusted at all (Hosting:BehindProxy), so what is left is that Hosting:KnownProxies doesn't have it.
public sealed record ProxyTrouble(string Address, bool BehindProxy);

// Forwarded headers from anywhere but a trusted proxy are ignored, as they must be, but silently: a shelf with the wrong
// address in Hosting:KnownProxies looks fine, while its cookies aren't kept to HTTPS and its passkeys fail. This says so.
// It changes nothing about who is trusted. Anyone can send such a header, so an admin is only ever told about the
// request they are making themselves, never about someone else's; the log names the address and leaves it to them.
public static class ProxyCheck
{
    private static readonly object Key = new();

    // How many addresses are named in the log before it stops: a stranger sending the header can't fill it.
    public const int MaxLogged = 10;

    // Goes before the forwarded headers are read, while the address is still the one that connected.
    public static void Use(WebApplication app, bool behindProxy, IReadOnlyList<System.Net.IPNetwork> known)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Shelf.Proxy");
        var logged = new ConcurrentDictionary<string, bool>();
        app.Use(async (context, next) =>
        {
            if (Consider(context, behindProxy, known) is { } trouble)
            {
                context.Items[Key] = trouble;
                if (logged.Count < MaxLogged && logged.TryAdd(trouble.Address, true))
                {
                    logger.LogWarning(
                        "A request from {Address} said it came over HTTPS, and was taken for plain HTTP: {Reason}. If that address is your reverse proxy, set Hosting:BehindProxy to true and have the address in Hosting:KnownProxies. If it isn't, there is nothing to do.",
                        trouble.Address,
                        behindProxy ? "the address isn't in Hosting:KnownProxies" : "Hosting:BehindProxy isn't on");
                }
            }

            await next();
        });
    }

    // What went wrong with this request, if the proxy's word on it was ignored.
    public static ProxyTrouble? Find(HttpContext? context) =>
        context is { Request.IsHttps: false } && context.Items.TryGetValue(Key, out var found) ? found as ProxyTrouble : null;

    private static ProxyTrouble? Consider(HttpContext context, bool behindProxy, IReadOnlyList<System.Net.IPNetwork> known)
    {
        // The last of them is the nearest proxy's, the one Shelf would go by.
        var said = context.Request.Headers["X-Forwarded-Proto"].ToString().Split(',')[^1].Trim();
        if (context.Request.IsHttps || !said.Equals("https", StringComparison.OrdinalIgnoreCase) || context.Connection.RemoteIpAddress is not { } peer)
        {
            return null;
        }

        // An IPv4 address on a socket that takes both comes as ::ffff:10.0.0.2; it is written, and matched, as 10.0.0.2.
        var address = peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer;
        return behindProxy && (known.Count == 0 || known.Any(network => network.Contains(address) || network.Contains(peer)))
            ? null
            : new ProxyTrouble(address.ToString(), behindProxy);
    }
}
