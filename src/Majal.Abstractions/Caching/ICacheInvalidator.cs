using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>
/// Removes cached data by tag. Majal calls it after a commit that changed a <see cref="CachedAttribute"/> entity; the
/// application decides what a tag means, for example by forwarding to <c>HybridCache.RemoveByTagAsync</c>.
/// </summary>
public interface ICacheInvalidator
{
    /// <summary>Invalidates everything cached under <paramref name="tags"/>.</summary>
    Task InvalidateAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken);
}
