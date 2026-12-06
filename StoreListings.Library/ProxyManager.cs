using System.Diagnostics.CodeAnalysis;
using System.Net;
using StoreListings.Library.Internal;

namespace StoreListings.Library;

/// <summary>
/// Configures proxy settings for StoreListings HTTP requests.
/// </summary>
public static class ProxyManager
{
    /// <summary>
    /// Gets or sets the proxy used for all Store and FE3 HTTP requests.
    /// Defaults to <see cref="HttpClient.DefaultProxy"/> (OS system proxy).
    /// Set to <see langword="null"/> for a direct connection.
    /// </summary>
    /// <remarks>
    /// The new proxy is resolved per request, so it takes effect on the next
    /// request after being set. Requests already in flight complete on the
    /// connection they started with.
    /// </remarks>
    public static IWebProxy? Proxy
    {
        get => Helpers.Proxy;
        set => Helpers.Proxy = value;
    }

    /// <summary>
    /// A proxy that routes each request through the current <see cref="Proxy"/> (direct when it is
    /// <see langword="null"/>). Give it to your own <see cref="SocketsHttpHandler"/> so its requests
    /// follow the same setting, including later changes.
    /// </summary>
    public static IWebProxy SharedProxy => Helpers.SharedProxy;

    /// <summary>
    /// The proxy URL schemes .NET can send requests through: http, https, socks4, socks4a and socks5.
    /// </summary>
    public static IReadOnlyList<string> SupportedSchemes { get; } = ["http", "https", "socks4", "socks4a", "socks5"];

    private const int DefaultSocksPort = 1080;

    /// <summary>
    /// Parses a proxy URL such as "127.0.0.1:8080" or "socks5://user:pass@host:1080". The scheme
    /// defaults to http and a SOCKS port to 1080; anything after the host and port is rejected.
    /// </summary>
    /// <param name="proxyUri">The proxy URL.</param>
    /// <param name="address">The proxy without its credentials, e.g. "socks5://host:1080/".</param>
    /// <param name="credentials">The user name and password in the URL, if any.</param>
    /// <returns>Whether <paramref name="proxyUri"/> is a supported proxy URL.</returns>
    public static bool TryParseProxyUri(
        string? proxyUri,
        [NotNullWhen(true)] out Uri? address,
        out NetworkCredential? credentials
    )
    {
        address = null;
        credentials = null;
        string text = proxyUri?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return false;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "http://" + text;
        if (
            !Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)
            || !SupportedSchemes.Contains(uri.Scheme)
            || string.IsNullOrEmpty(uri.Host)
            || uri.PathAndQuery is not ("/" or "")
            || uri.Fragment.Length > 0
        )
            return false;

        // Only the SOCKS schemes have no default port.
        address = new UriBuilder(uri.Scheme, uri.Host, uri.Port > 0 ? uri.Port : DefaultSocksPort).Uri;
        if (uri.UserInfo.Length > 0)
        {
            int separator = uri.UserInfo.IndexOf(':');
            credentials = separator < 0
                ? new NetworkCredential(Uri.UnescapeDataString(uri.UserInfo), string.Empty)
                : new NetworkCredential(
                    Uri.UnescapeDataString(uri.UserInfo[..separator]),
                    Uri.UnescapeDataString(uri.UserInfo[(separator + 1)..])
                );
        }
        return true;
    }

    /// <summary>
    /// Sets the proxy using a proxy URL (e.g., "http://127.0.0.1:8080" or
    /// "socks5://user:pass@127.0.0.1:1080"); see <see cref="TryParseProxyUri"/>.
    /// </summary>
    /// <param name="proxyUri">The proxy URL string.</param>
    /// <param name="credentials">Credentials for proxy authentication; when <see langword="null"/>, those in the URL are used.</param>
    /// <exception cref="ArgumentException"><paramref name="proxyUri"/> is not a supported proxy URL.</exception>
    public static void SetProxy(string proxyUri, ICredentials? credentials = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proxyUri);
        // The URL may hold a password, so it stays out of the message.
        if (!TryParseProxyUri(proxyUri, out Uri? address, out NetworkCredential? urlCredentials))
            throw new ArgumentException("Not a supported proxy URL.", nameof(proxyUri));
        Proxy = new WebProxy(address) { Credentials = credentials ?? urlCredentials };
    }

    /// <summary>
    /// Sets the proxy using a <see cref="Uri"/> object; see <see cref="SetProxy(string, ICredentials?)"/>.
    /// </summary>
    /// <param name="proxyUri">The proxy <see cref="Uri"/>.</param>
    /// <param name="credentials">Credentials for proxy authentication; when <see langword="null"/>, those in the URL are used.</param>
    /// <exception cref="ArgumentException"><paramref name="proxyUri"/> is not a supported proxy URL.</exception>
    public static void SetProxy(Uri proxyUri, ICredentials? credentials = null)
    {
        ArgumentNullException.ThrowIfNull(proxyUri);
        SetProxy(proxyUri.OriginalString, credentials);
    }

    /// <summary>
    /// Configures the library to use the operating system default / environment proxy.
    /// </summary>
    public static void UseSystemProxy() => Proxy = HttpClient.DefaultProxy;

    /// <summary>
    /// Disables any proxy and routes requests directly.
    /// </summary>
    public static void UseDirect() => Proxy = null;

    /// <summary>
    /// Gets whether requests are currently routed directly without a proxy.
    /// </summary>
    public static bool IsDirect => Proxy is null;

    /// <summary>
    /// Gets whether a proxy (system or custom) is currently configured.
    /// </summary>
    public static bool HasProxy => Proxy is not null;
}
