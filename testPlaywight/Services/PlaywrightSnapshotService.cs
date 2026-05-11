using Microsoft.Playwright;

namespace testPlaywight.Services;

public sealed class PlaywrightSnapshotService
{
    public async Task<PageSnapshot> CaptureAsync(string url, CancellationToken cancellationToken = default)
    {
        var multi = await CaptureAsync(url, new[]
        {
            new ViewportPreset("Desktop", 1440, 900),
        }, cancellationToken);

        var first = multi.Viewports[0];
        return new PageSnapshot(multi.Url, first.Html, first.ScreenshotPng);
    }

    public async Task<MultiViewportSnapshot> CaptureAsync(string url, IReadOnlyList<ViewportPreset> viewports, CancellationToken cancellationToken = default)
    {
        if (viewports is null || viewports.Count == 0)
        {
            throw new ArgumentException("At least one viewport is required.", nameof(viewports));
        }

        var uri = UrlGuard.NormalizeAndValidateUrl(url);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
        });
        var results = new List<ViewportSnapshot>(capacity: viewports.Count);

        foreach (var viewport in viewports)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize
                {
                    Width = viewport.Width,
                    Height = viewport.Height,
                },
                IgnoreHTTPSErrors = true,
            });

            var page = await context.NewPageAsync();

            await page.GotoAsync(uri.ToString(), new PageGotoOptions
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 45_000,
            });

            var html = await page.ContentAsync();
            var screenshot = await page.ScreenshotAsync(new PageScreenshotOptions
            {
                FullPage = true,
                Type = ScreenshotType.Png,
            });

            results.Add(new ViewportSnapshot(viewport.Name, viewport.Width, viewport.Height, html, screenshot));
        }

        return new MultiViewportSnapshot(uri.ToString(), results);
    }
}
