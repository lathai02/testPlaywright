namespace testPlaywight.Services;

public sealed record ViewportSnapshot(
    string ViewportName,
    int Width,
    int Height,
    string Html,
    byte[] ScreenshotPng
);
