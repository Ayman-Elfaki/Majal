using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;
using Wolverine.Util;

namespace Majal;

/// <summary>Work that waits for one feature, with its input as JSON.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record FeatureMessage<TSlice>(string Input);

internal static class FeatureMessage
{
    private static readonly MethodInfo Open = typeof(FeatureMessage).GetMethod(nameof(Create), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, Func<string, object>> Factories = [];

    public static object Of(BackgroundWork work) =>
        Factories.GetOrAdd(work.Feature.SliceType, static type => Open.MakeGenericMethod(type).CreateDelegate<Func<string, object>>())(StoredJson.Write(work.Input, work.Feature.InputType));

    private static object Create<TSlice>(string input) => new FeatureMessage<TSlice>(input);
}

/// <summary>
/// Stores a message under the name of its feature, as the generic types would all have the same one. Wolverine keeps its
/// names for the whole process, so this does too.
/// </summary>
internal sealed class FeatureNaming : IMessageTypeNaming
{
    private static readonly ConcurrentDictionary<Type, string> Names = [];

    public static void Add(BackgroundFeature feature) => Names[typeof(FeatureMessage<>).MakeGenericType(feature.SliceType)] = feature.Name;

    public bool TryDetermineName(Type messageType, out string messageTypeName) => Names.TryGetValue(messageType, out messageTypeName!);
}

/// <summary>Runs a feature for its messages. When it throws, Wolverine decides about the next attempt.</summary>
internal sealed class FeatureHandler<TSlice>(BackgroundFeature feature) : MessageHandler<FeatureMessage<TSlice>>
{
    protected override Task HandleAsync(FeatureMessage<TSlice> message, MessageContext context, CancellationToken cancellation) =>
        feature.RunAsync(context.Runtime.Services.GetRequiredService<IServiceScopeFactory>(), StoredJson.Read(message.Input, feature.InputType),
            services => services.GetRequiredService<WolverineOutbox>().Handling = context, cancellation);
}
