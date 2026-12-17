namespace Majal;

/// <summary>
/// A request that carries the version of an aggregate its caller read, such as an edit form's DTO:
/// <c>db.AssertVersion(aggregate, request)</c> then makes the save fail when the aggregate changed since. <c>[DtoFor]</c>
/// DTOs implement it with <c>ExpectedVersion = true</c>.
/// </summary>
public interface IExpectedVersion
{
    /// <summary>The version the caller read, or <see langword="null"/> to skip the check.</summary>
    uint? ExpectedVersion { get; }
}
