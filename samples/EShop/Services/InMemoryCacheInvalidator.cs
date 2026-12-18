using System.Collections.Concurrent;

namespace EShop.Services;

/// <summary>
/// Logs and records cache tags invalidated by <see cref="CachedAttribute"/> entities after commit.
/// </summary>
[Singleton, Singleton<ICacheInvalidator>]
public sealed class InMemoryCacheInvalidator(ILogger<InMemoryCacheInvalidator> logger) : ICacheInvalidator
{
    private readonly ConcurrentQueue<string> _invalidatedTags = new();

    public IReadOnlyCollection<string> InvalidatedTags => _invalidatedTags.ToArray();

    public void Clear()
    {
        while (_invalidatedTags.TryDequeue(out _)) { }
    }

    public Task InvalidateAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
    {
        foreach (var tag in tags)
        {
            _invalidatedTags.Enqueue(tag);
            logger.LogInformation("Invalidated cache tag {Tag}", tag);
        }

        return Task.CompletedTask;
    }
}
