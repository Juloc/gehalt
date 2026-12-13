// stopgap, hand over to base (C-14)
using System.Net;
using System.Net.Sockets;

namespace Gehalt.Integrations.Paperless;

/// <summary>A connection was refused because of where it would go (the code <c>paperless.address_not_allowed</c>); carried through the exceptions of the HTTP client.</summary>
public sealed class PaperlessAddressException(string message) : IOException(message);

/// <summary>
/// Where a Paperless may be: https anywhere that is allowed, plain http only inside the own network (a private address); never this machine itself (loopback), link-local (169.254/16, fe80::/10, where cloud metadata lives), "any", multicast
/// or the metadata addresses of AWS (<c>fd00:ec2::/32</c>). The judgement is made on what the name RESOLVES to when the connection is made, not on how it was typed (a name without a dot may resolve through the search domain to a public address);
/// wrapped IPv4 (mapped, NAT64, compatible) is unwrapped first.
/// Copy of the base's <c>HubDirectory.Unwrap</c>, <c>Allowed</c>, <c>Inside</c> and <c>GuardedConnectAsync</c> (internal there), with loopback refused: the base to make it public.
/// </summary>
public static class PaperlessAddress
{
    public const string Code = "paperless.address_not_allowed";

    /// <summary>The address as it is kept: https or http, a host, no user, no query, no fragment, a path that ends in a slash; null when it is none of that (or a literal address that is not allowed).</summary>
    public static Uri? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 300) return null;
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.Host.Length == 0 || uri.UserInfo.Length > 0 || uri.AbsolutePath.Any(char.IsControl)) return null;
        // "localhost" is this machine whatever it resolves to; other names are judged when the connection is made
        if (uri.IdnHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return null;
        var plain = uri.Scheme == Uri.UriSchemeHttp;
        // a literal address can be judged now; a name is judged when the connection is made
        if (IPAddress.TryParse(uri.DnsSafeHost, out var literal) && Judge([literal], plain).Length == 0) return null;
        var builder = new UriBuilder(uri) { Query = "", Fragment = "" };
        if (!builder.Path.EndsWith('/')) builder.Path += "/";
        return builder.Uri;
    }

    /// <summary>The IPv4 address an IPv6 address carries, if it carries one: IPv4-mapped (<c>::ffff:a.b.c.d</c>), NAT64 (<c>64:ff9b::/96</c> and <c>64:ff9b:1::/48</c>) and the old IPv4-compatible form; else the address itself.</summary>
    public static IPAddress Unwrap(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) return a.MapToIPv4();
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return a;
        var b = a.GetAddressBytes();
        var nat64 = b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && (b[4..12].All(x => x == 0) || (b[4] == 0x00 && b[5] == 0x01));
        var compatible = b[..12].All(x => x == 0) && !(b[12] == 0 && b[13] == 0 && b[14] == 0 && b[15] <= 1);     // not :: and not ::1
        return nat64 || compatible ? new IPAddress(b[12..16]) : a;
    }

    /// <summary>Whether this server may connect to the address at all: not "any", multicast, loopback, link-local, 0/8, the metadata addresses.</summary>
    public static bool Allowed(IPAddress address)
    {
        var a = Unwrap(address);
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.IsIPv6Multicast || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal) return false;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork) return !(b[0] == 0 || (b[0] == 169 && b[1] == 254) || b[0] >= 224);
        return !(b[0] == 0xfd && b[1] == 0x00 && b[2] == 0x0e && b[3] == 0xc2);
    }

    /// <summary>Whether the address is in a private network (10/8, 172.16/12, 192.168/16, fc00::/7): the only places plain http may go.</summary>
    public static bool Inside(IPAddress address)
    {
        var a = Unwrap(address);
        var b = a.GetAddressBytes();
        return a.AddressFamily == AddressFamily.InterNetwork
            ? b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
            : (b[0] & 0xfe) == 0xfc;
    }

    /// <summary>What of the resolved addresses may be connected to: allowed ones, and for plain http only those inside.</summary>
    public static IPAddress[] Judge(IEnumerable<IPAddress> resolved, bool plain) => resolved.Where(a => Allowed(a) && (!plain || Inside(a))).ToArray();

    /// <summary>Only for tests: names resolved by the test instead of DNS, for the calls of this async flow.</summary>
    public static readonly AsyncLocal<Func<string, IPAddress[]>?> TestResolve = new();

    /// <summary>The connect callback of the client: resolves the name itself, judges what it resolved to and connects to that, so the address that was judged is the address that is used.</summary>
    public static async ValueTask<Stream> GuardedConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var resolved = TestResolve.Value is { } resolve ? resolve(host) : await Dns.GetHostAddressesAsync(host, ct);
        var plain = !string.Equals(context.InitialRequestMessage.RequestUri?.Scheme, "https", StringComparison.OrdinalIgnoreCase);
        var addresses = Judge(resolved, plain);
        if (addresses.Length == 0) throw new PaperlessAddressException(plain ? "Plain http is allowed only inside the own network." : "This address is not allowed.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct); return new NetworkStream(socket, ownsSocket: true); }
        catch { socket.Dispose(); throw; }
    }
}
