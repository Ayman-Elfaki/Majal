namespace Majal;

#nullable enable

/// <summary>Stores <see cref="ProtectedAttribute"/> properties encrypted with ASP.NET Core Data Protection.</summary>
public static class MajalDataProtection
{
    /// <summary>The purpose every protector Majal creates starts with.</summary>
    public const string RootPurpose = "Majal.Protected";

    /// <summary>
    /// Encrypts the <see cref="ProtectedAttribute"/> properties with protectors from <paramref name="provider"/>.
    /// <c>MajalDbContext</c> calls it with the provider of its application services; call it yourself in
    /// <c>ConfigureConventions</c> for another context.
    /// </summary>
    public static global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajalDataProtection(
        this global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? provider)
    {
        if (configurationBuilder is null) throw new global::System.ArgumentNullException(nameof(configurationBuilder));
        configurationBuilder.Conventions.Add(_ => new ProtectedPropertyConvention(provider));
        return configurationBuilder;
    }
}

/// <summary>Gives each <see cref="ProtectedAttribute"/> string property a <see cref="ProtectedValueConverter"/>.</summary>
public sealed class ProtectedPropertyConvention(global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? provider)
    : global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IModelFinalizingConvention
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(
        global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder modelBuilder,
        global::Microsoft.EntityFrameworkCore.Metadata.Conventions.IConventionContext<global::Microsoft.EntityFrameworkCore.Metadata.Builders.IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        foreach (var property in entityType.GetDeclaredProperties())
        {
            if (property.PropertyInfo is not { } info) continue;
            var attribute = (ProtectedAttribute?)global::System.Attribute.GetCustomAttribute(info, typeof(ProtectedAttribute), inherit: true);
            if (attribute is null) continue;

            if (property.ClrType != typeof(string))
                throw new global::System.InvalidOperationException(
                    $"{entityType.ClrType.Name}.{info.Name} is [Protected] but is a {property.ClrType.Name}; only string properties can be protected.");
            if (provider is null)
                throw new global::System.InvalidOperationException(
                    $"{entityType.ClrType.Name}.{info.Name} is [Protected], but the context has no IDataProtectionProvider. " +
                    "Register Data Protection (services.AddDataProtection()) and create the context through dependency injection, " +
                    "or call UseMajalDataProtection(provider) in ConfigureConventions.");

            var purpose = attribute.Purpose ?? $"{entityType.ClrType.Name}.{info.Name}";
            var protector = global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.CreateProtector(
                provider, MajalDataProtection.RootPurpose, purpose);
            property.Builder.HasConversion(new ProtectedValueConverter(protector));
        }
    }
}

/// <summary>Protects a string on its way to the database and unprotects it on its way back.</summary>
public sealed class ProtectedValueConverter(global::Microsoft.AspNetCore.DataProtection.IDataProtector protector)
    : global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<string, string>(
        value => global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Protect(protector, value),
        stored => global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Unprotect(protector, stored));

public abstract partial class MajalDbContext<TLocale>
{
    partial void ConfigureOptionalConventions(Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder)
    {
        var services = Services ?? _applicationServices;
        configurationBuilder.UseMajalDataProtection(
            services?.GetService(typeof(global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider))
                as global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider);
    }
}
