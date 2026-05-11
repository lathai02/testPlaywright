using System.Net;

namespace testPlaywight.Services;

public static class UrlGuard
{
    public static Uri NormalizeAndValidateUrl(string url)
    {
        url = (url ?? string.Empty).Trim();
        if (url.Length == 0)
        {
            throw new ArgumentException("URL is required.", nameof(url));
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            if (Uri.TryCreate($"https://{url}", UriKind.Absolute, out var httpsUri))
            {
                uri = httpsUri;
            }
            else
            {
                throw new ArgumentException("Invalid URL format.", nameof(url));
            }
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("Only http/https URLs are supported.", nameof(url));
        }

        // Basic SSRF guard rails for a demo: block localhost and private network targets.
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Localhost URLs are not allowed.", nameof(url));
        }

        if (IPAddress.TryParse(uri.Host, out var ip) && IsPrivateOrLoopback(ip))
        {
            throw new ArgumentException("Private/loopback IPs are not allowed.", nameof(url));
        }

        return uri;
    }

    public static Uri StripFragment(Uri uri)
    {
        if (string.IsNullOrEmpty(uri.Fragment))
        {
            return uri;
        }

        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        return builder.Uri;
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            // Unique local address fc00::/7
            var bytes = ip.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return false;
    }
}
