using System;
using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>Persistence-agnostic unit of work supporting transactional saves and after-commit callbacks.</summary>
public interface IMajalUnitOfWork
{
    /// <summary>Persists pending changes.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Queues an action to run once the current save or enclosing transaction commits.</summary>
    void AfterCommit(Func<CancellationToken, Task> action);
}
