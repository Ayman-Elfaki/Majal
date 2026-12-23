using System.Security.Claims;
using Majal;

namespace Majal
{
    /// <summary>Set by whatever starts the work. Until then it is somebody unknown, who sees nothing that is scoped.</summary>
    internal sealed class Caller : ICaller
    {
        public ClaimsPrincipal User { get; private set; } = Nobody;

        public bool IsSystem { get; private set; }

        public string? Id => User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;

        internal static ClaimsPrincipal Nobody => new(new ClaimsIdentity());

        public void Become(ClaimsPrincipal user) => (User, IsSystem) = (user, false);

        public void BecomeSystem() => (User, IsSystem) = (Nobody, true);

        /// <summary>Lets the application act for the caller, who is still the one behind it, until the result is disposed.</summary>
        public IDisposable ActForUser()
        {
            var before = IsSystem;
            IsSystem = true;
            return new Restore(this, before);
        }

        private sealed class Restore(Caller caller, bool isSystem) : IDisposable
        {
            public void Dispose() => caller.IsSystem = isSystem;
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection
{
    public static class MajalCallerExtensions
    {
        /// <summary>
        /// Runs what follows in this scope as the application itself, which sees everything. For seed data, maintenance and
        /// tests; features set their caller themselves.
        /// </summary>
        /// <remarks>Events only have reactions and subscribers inside a feature: saving and committing by hand runs none.</remarks>
        public static void ActAsSystem(this IServiceProvider services) => services.GetRequiredService<Caller>().BecomeSystem();

        /// <summary>Runs what follows in this scope for <paramref name="user"/>.</summary>
        public static void ActAs(this IServiceProvider services, ClaimsPrincipal user) => services.GetRequiredService<Caller>().Become(user);
    }
}
