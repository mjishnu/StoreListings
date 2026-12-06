using System.Collections.Concurrent;
using System.Net;

namespace StoreListings.Library.Internal;

internal sealed class DynamicWebProxy : IWebProxy, ICredentials
{
    private volatile ProxyState _state = new(HttpClient.DefaultProxy);

    public IWebProxy? InnerProxy
    {
        get => _state.Proxy;
        set => _state = new ProxyState(value);
    }

    // SocketsHttpHandler reads Credentials once, when it is created, so hand it this forwarder.
    // Credentials still belong to the proxy authority, never merely to the latest setting.
    public ICredentials? Credentials
    {
        get => this;
        set
        {
            var proxy = _state.Proxy;
            if (proxy is not null)
                proxy.Credentials = value;
        }
    }

    public NetworkCredential? GetCredential(Uri uri, string authType)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var state = _state;
        return state.IsAuthorized(uri) ? state.Proxy?.Credentials?.GetCredential(uri, authType) : null;
    }

    public Uri? GetProxy(Uri destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var state = _state;
        var proxy = state.Proxy;
        var address = proxy?.GetProxy(destination);
        if (address is not null && address != destination)
            state.Authorize(address);
        return address;
    }

    public bool IsBypassed(Uri host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var proxy = _state.Proxy;
        return proxy is null || proxy.IsBypassed(host);
    }

    private sealed class ProxyState
    {
        private readonly ConcurrentDictionary<string, byte> _authorities = new(StringComparer.OrdinalIgnoreCase);

        public ProxyState(IWebProxy? proxy)
        {
            Proxy = proxy;
            // An explicit proxy also authorizes credential updates at the same endpoint before
            // a new request resolves its route. System/PAC proxies authorize their actual routes.
            if (proxy is WebProxy { Address: { } address })
                Authorize(address);
        }

        public IWebProxy? Proxy { get; }

        public void Authorize(Uri address)
        {
            if (address.IsAbsoluteUri)
                _authorities.TryAdd(Authority(address), 0);
        }

        public bool IsAuthorized(Uri address) =>
            address.IsAbsoluteUri && _authorities.ContainsKey(Authority(address));

        private static string Authority(Uri address) => $"{address.Scheme}://{address.IdnHost}:{address.Port}";
    }
}
