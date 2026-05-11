namespace testPlaywight.Services;

public sealed record PageSnapshot(
    string Url,
    string Html,
    byte[] ScreenshotPng
);
