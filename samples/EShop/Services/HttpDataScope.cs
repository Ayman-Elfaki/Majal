namespace EShop.Services;

/// <summary>
/// Reads the caller's allowed store ids from the optional <c>X-Store-Id</c> header (comma-separated GUIDs).
/// Defaults to <see cref="DataScope{TKey}.Unrestricted"/> when omitted.
/// </summary>
[Scoped<IDataScope<Guid>>]
public sealed class HttpDataScope(IHttpContextAccessor accessor) : IDataScope<Guid>
{
    public const string HeaderName = "X-Store-Id";

    private IDataScope<Guid>? _resolved;

    private IDataScope<Guid> Current => _resolved ??= Resolve();

    public bool IsRestricted => Current.IsRestricted;

    public IReadOnlyCollection<Guid> Keys => Current.Keys;

    private IDataScope<Guid> Resolve()
    {
        var raw = accessor.HttpContext?.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(raw)) return DataScope<Guid>.Unrestricted;

        var keys = new List<Guid>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var id)) keys.Add(id);
        }

        return keys.Count > 0 ? DataScope<Guid>.To(keys) : DataScope<Guid>.Unrestricted;
    }
}
