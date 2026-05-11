namespace testPlaywight.Services;

public interface IAiReviewClient
{
    Task<string> ReviewAsync(PageSnapshot snapshot, CancellationToken cancellationToken = default);
}
