namespace Majal;

#nullable enable

internal static class MajalInterceptorHelpers
{
    public static global::System.Data.Common.DbTransaction? ActiveTransaction(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var current = context.Database.CurrentTransaction;
        return current is null
            ? null
            : global::Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(current);
    }

    public static bool Matches(
        global::System.WeakReference<global::System.Data.Common.DbTransaction> reference,
        global::System.Data.Common.DbTransaction? current) =>
        current is not null && reference.TryGetTarget(out var target) && ReferenceEquals(target, current);

    public static global::Microsoft.Extensions.Logging.ILogger<T>? CreateLogger<T>(global::Microsoft.EntityFrameworkCore.DbContext context)
    {
        var loggers = (global::Microsoft.Extensions.Logging.ILoggerFactory?)
            ((global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)context)
            .Instance.GetService(typeof(global::Microsoft.Extensions.Logging.ILoggerFactory));
        return loggers is null ? null : global::Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<T>(loggers);
    }
}
