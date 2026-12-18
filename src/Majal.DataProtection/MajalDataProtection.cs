namespace Majal;

#nullable enable

/// <summary>Stores <see cref="ProtectedAttribute"/> properties encrypted with ASP.NET Core Data Protection.</summary>
public static class MajalDataProtection
{
    /// <summary>The purpose every protector Majal creates starts with.</summary>
    public const string RootPurpose = "Majal.Protected";

    /// <summary>
    /// Enables <see cref="ProtectedAttribute"/> encryption for <see cref="MajalDbContext{TLocale}"/> and
    /// <c>UseMajal(this)</c> models using the context's
    /// <see cref="global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider"/>.
    /// </summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddMajalDataProtection(
        this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        if (services is null) throw new global::System.ArgumentNullException(nameof(services));
        return services.AddMajalModelContributor<DataProtectionModelContributor>();
    }

    /// <summary>
    /// Encrypts the <see cref="ProtectedAttribute"/> properties with protectors from <paramref name="provider"/>.
    /// <c>AddMajalDataProtection</c> applies this automatically; call it yourself in <c>ConfigureConventions</c> when
    /// configuring Data Protection manually.
    /// </summary>
    public static global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder UseMajalDataProtection(
        this global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
        global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? provider)
    {
        if (configurationBuilder is null) throw new global::System.ArgumentNullException(nameof(configurationBuilder));
        configurationBuilder.Conventions.Add(_ => new ProtectedPropertyConvention(provider));
        return configurationBuilder;
    }

    private sealed class DataProtectionModelContributor : IMajalModelContributor
    {
        public void ConfigureConventions(
            global::Microsoft.EntityFrameworkCore.ModelConfigurationBuilder configurationBuilder,
            global::System.IServiceProvider? services)
        {
            var provider = services?.GetService(typeof(global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider))
                as global::Microsoft.AspNetCore.DataProtection.IDataProtectionProvider;
            configurationBuilder.UseMajalDataProtection(provider);
        }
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
        {
            foreach (var property in entityType.GetDeclaredProperties())
                Apply(entityType.ClrType, property);

            foreach (var complex in entityType.GetDeclaredComplexProperties())
                ApplyComplex(complex.ComplexType);
        }
    }

    private void ApplyComplex(global::Microsoft.EntityFrameworkCore.Metadata.IConventionComplexType complexType)
    {
        foreach (var property in complexType.GetDeclaredProperties())
            Apply(complexType.ClrType, property);

        foreach (var nested in complexType.GetDeclaredComplexProperties())
            ApplyComplex(nested.ComplexType);
    }

    private void Apply(global::System.Type declaringType, global::Microsoft.EntityFrameworkCore.Metadata.IConventionProperty property)
    {
        if (property.PropertyInfo is not { } info) return;
        var attribute = (ProtectedAttribute?)global::System.Attribute.GetCustomAttribute(info, typeof(ProtectedAttribute), inherit: true);
        if (attribute is null) return;

        if (property.ClrType != typeof(string))
            throw new global::System.InvalidOperationException(
                $"{declaringType.Name}.{info.Name} is [Protected] but is a {property.ClrType.Name}; only string properties can be protected.");
        if (provider is null)
            throw new global::System.InvalidOperationException(
                $"{declaringType.Name}.{info.Name} is [Protected], but the context has no IDataProtectionProvider. " +
                "Register Data Protection (services.AddDataProtection()) and create the context through dependency injection, " +
                "or call UseMajalDataProtection(provider) in ConfigureConventions.");

        var purpose = attribute.Purpose ?? $"{declaringType.Name}.{info.Name}";
        var protector = global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.CreateProtector(
            provider, MajalDataProtection.RootPurpose, purpose);
        property.Builder.HasConversion(new ProtectedValueConverter(protector));
    }
}

/// <summary>Protects a string on its way to the database and unprotects it on its way back.</summary>
public sealed class ProtectedValueConverter(global::Microsoft.AspNetCore.DataProtection.IDataProtector protector)
    : global::Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<string, string>(
        value => global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Protect(protector, value),
        stored => global::Microsoft.AspNetCore.DataProtection.DataProtectionCommonExtensions.Unprotect(protector, stored));
