using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using Microsoft.EntityFrameworkCore.Update.Internal;

#pragma warning disable EF1001 // This takes the place of an internal class, and leaves everything else in the order of that one.

namespace Majal;

/// <summary>
/// Updates a row that makes room before the one that takes its place, like the tab that is settled before the one that is opened
/// again. EF Core orders the rows of a table by their keys, and does not know that a unique index holds in some states only.
/// </summary>
internal sealed class UpdateOrder : IComparer<IReadOnlyModificationCommand>
{
    private readonly ModificationCommandComparer _inner = new();

    public int Compare(IReadOnlyModificationCommand? x, IReadOnlyModificationCommand? y) =>
        x is { EntityState: EntityState.Modified or EntityState.Added } && y is { EntityState: EntityState.Modified or EntityState.Added } && x.TableName == y.TableName && x.Schema == y.Schema && RankOf(x).CompareTo(RankOf(y)) is not 0 and var order
            ? order
            : _inner.Compare(x, y);

    private static int RankOf(IReadOnlyModificationCommand command) => command.Entries is [var row, ..]
        ? UniqueRules.MoveOf(row) switch
        {
            (true, false) => 0,
            (false, false) => 1,
            (true, true) => 2,
            (false, true) => 3,
        }
        : 1;
}
