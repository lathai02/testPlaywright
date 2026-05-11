using System.Xml.Linq;
using Microsoft.Playwright;

namespace testPlaywight.Services;

public sealed class SiteDiscoveryService(HttpClient httpClient)
{
    public async Task<IReadOnlyList<string>> DiscoverImportantPagesAsync(string startUrl, int maxPages = 25, int maxDepth = 2, CancellationToken cancellationToken = default)
    {
        if (maxPages <= 0)
        {
            return Array.Empty<string>();
        }

        if (maxDepth < 0)
        {
            maxDepth = 0;
        }

        var startUri = UrlGuard.NormalizeAndValidateUrl(startUrl);
        startUri = UrlGuard.StripFragment(startUri);

        var origin = new Uri(startUri.GetLeftPart(UriPartial.Authority));

        var urls = new List<Uri>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool TryAdd(Uri uri)
        {
            uri = UrlGuard.StripFragment(uri);
            if (!string.Equals(uri.Host, origin.Host, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var key = uri.ToString();
            if (seen.Add(key))
            {
                urls.Add(uri);
                return true;
            }

            return false;
        }

        TryAdd(startUri);

        foreach (var uri in await DiscoverFromSitemapsAsync(origin, cancellationToken))
        {
            if (urls.Count >= maxPages)
            {
                break;
            }

            TryAdd(uri);
        }

        if (urls.Count < maxPages && maxDepth > 0)
        {
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
            });

            var queue = new Queue<(Uri Uri, int Depth)>();
            queue.Enqueue((startUri, 0));

            var crawled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (queue.Count > 0 && urls.Count < maxPages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var (current, depth) = queue.Dequeue();
                var key = current.ToString();
                if (!crawled.Add(key))
                {
                    continue;
                }

                var links = await ExtractLinksAsync(current, browser, cancellationToken);
                foreach (var link in links)
                {
                    if (urls.Count >= maxPages)
                    {
                        break;
                    }

                    if (!TryAdd(link))
                    {
                        continue;
                    }

                    if (depth + 1 <= maxDepth)
                    {
                        queue.Enqueue((link, depth + 1));
                    }
                }
            }
        }

        return urls.Take(maxPages).Select(u => u.ToString()).ToArray();
    }

    private async Task<IReadOnlyList<Uri>> ExtractLinksAsync(Uri pageUri, IBrowser browser, CancellationToken cancellationToken)
    {
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
            IgnoreHTTPSErrors = true,
        });

        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync(pageUri.ToString(), new PageGotoOptions
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 45_000,
            });
        }
        catch
        {
            return Array.Empty<Uri>();
        }

        var hrefs = await page.EvaluateAsync<string[]>("""
            () => Array.from(new Set(Array.from(document.querySelectorAll('a[href]')).map(a => a.href).filter(Boolean)))
        """);

        var origin = new Uri(pageUri.GetLeftPart(UriPartial.Authority));
        var results = new List<Uri>();

        foreach (var href in hrefs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Uri.TryCreate(href, UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) && !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(uri.Host, origin.Host, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            uri = UrlGuard.StripFragment(uri);
            if (IsLikelyHtmlPage(uri))
            {
                results.Add(uri);
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<Uri>> DiscoverFromSitemapsAsync(Uri origin, CancellationToken cancellationToken)
    {
        var sitemapUris = new List<Uri>();

        foreach (var robotsSitemap in await GetSitemapsFromRobotsAsync(origin, cancellationToken))
        {
            sitemapUris.Add(robotsSitemap);
        }

        if (sitemapUris.Count == 0)
        {
            sitemapUris.Add(new Uri(origin, "/sitemap.xml"));
        }

        var results = new List<Uri>();
        var visitedSitemaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        async Task FetchAndParseAsync(Uri sitemapUri)
        {
            if (!visitedSitemaps.Add(sitemapUri.ToString()))
            {
                return;
            }

            string xml;
            try
            {
                xml = await httpClient.GetStringAsync(sitemapUri, cancellationToken);
            }
            catch
            {
                return;
            }

            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch
            {
                return;
            }

            var root = doc.Root;
            if (root is null)
            {
                return;
            }

            var rootName = root.Name.LocalName;

            if (string.Equals(rootName, "sitemapindex", StringComparison.OrdinalIgnoreCase))
            {
                var locs = root.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value).ToArray();
                foreach (var loc in locs)
                {
                    if (Uri.TryCreate(loc.Trim(), UriKind.Absolute, out var childSitemap))
                    {
                        await FetchAndParseAsync(childSitemap);
                    }
                }

                return;
            }

            if (string.Equals(rootName, "urlset", StringComparison.OrdinalIgnoreCase))
            {
                var locs = root.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value).ToArray();
                foreach (var loc in locs)
                {
                    if (Uri.TryCreate(loc.Trim(), UriKind.Absolute, out var pageUri) && IsLikelyHtmlPage(pageUri))
                    {
                        results.Add(pageUri);
                    }
                }
            }
        }

        foreach (var sitemapUri in sitemapUris)
        {
            await FetchAndParseAsync(sitemapUri);
        }

        return results;
    }

    private async Task<IReadOnlyList<Uri>> GetSitemapsFromRobotsAsync(Uri origin, CancellationToken cancellationToken)
    {
        var robotsUri = new Uri(origin, "/robots.txt");
        string text;
        try
        {
            text = await httpClient.GetStringAsync(robotsUri, cancellationToken);
        }
        catch
        {
            return Array.Empty<Uri>();
        }

        var sitemaps = new List<Uri>();
        using var reader = new StringReader(text);
        while (await reader.ReadLineAsync() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("Sitemap:", StringComparison.OrdinalIgnoreCase))
            {
                var value = trimmed["Sitemap:".Length..].Trim();
                if (Uri.TryCreate(value, UriKind.Absolute, out var sitemap))
                {
                    sitemaps.Add(sitemap);
                }
            }
        }

        return sitemaps;
    }

    private static bool IsLikelyHtmlPage(Uri uri)
    {
        // Filter obvious static assets
        var path = uri.AbsolutePath;
        if (path.EndsWith("/"))
        {
            return true;
        }

        var lastSegment = path.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        var dot = lastSegment.LastIndexOf('.');
        if (dot < 0)
        {
            return true;
        }

        var ext = lastSegment[(dot + 1)..].ToLowerInvariant();

        // Known asset extensions to exclude.
        if (ext is "png" or "jpg" or "jpeg" or "gif" or "webp" or "svg" or "ico"
            or "css" or "js" or "map" or "json" or "xml" or "txt"
            or "pdf" or "zip" or "rar" or "7z"
            or "woff" or "woff2" or "ttf" or "otf" or "eot"
            or "mp4" or "webm" or "mp3")
        {
            return false;
        }

        // If it has an extension but it's not a typical asset, still treat it as a page.
        return true;
    }
}
