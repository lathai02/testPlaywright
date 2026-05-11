namespace testPlaywight.Services;

public sealed record MultiViewportSnapshot(
    string Url,
    IReadOnlyList<ViewportSnapshot> Viewports
);
