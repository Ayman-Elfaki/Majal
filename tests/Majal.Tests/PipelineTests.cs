using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.Tests;

public sealed class PipelineTests
{
    private sealed record Happened : IDomainEvent;

    private sealed class Slice : SubscriberSlice<Happened>
    {
        public int Runs { get; private set; }

        public override string Name => "Slice";

        protected override Task<SliceResult> HandleAsync(Happened input, SliceContext context, CancellationToken cancellationToken)
        {
            Runs++;
            return Task.FromResult<SliceResult>(new Completed(null));
        }
    }

    private sealed class RunsTwice : IBehavior
    {
        public async Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken)
        {
            await next();
            return await next();
        }
    }

    private sealed class Refuses : IBehavior
    {
        public Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken) =>
            Task.FromResult<SliceResult>(new Refused("off", "Switched off."));
    }

    [Fact]
    public async Task A_behavior_cannot_run_the_slice_twice()
    {
        var slice = new Slice();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync<RunsTwice>(slice));

        Assert.Contains(nameof(RunsTwice), error.Message);
        Assert.Equal(1, slice.Runs);
    }

    [Fact]
    public async Task A_behavior_can_keep_the_slice_from_running()
    {
        var slice = new Slice();

        Assert.True(await RunAsync<Refuses>(slice) is Refused { Code: "off" });
        Assert.Equal(0, slice.Runs);
    }

    private sealed class Echo : ReactionSlice<Happened>
    {
        public override string Name => "Echo";

        protected override Task<SliceResult> HandleAsync(Happened input, SliceContext context, CancellationToken cancellationToken)
        {
            context.Service<DomainEvents>().Add(input);
            return Task.FromResult<SliceResult>(new Completed(null));
        }
    }

    private sealed class EchoModule : IModule
    {
        public static string Name => "echo";

        public static void Describe(IModuleVisitor visitor) => visitor.Reaction<Echo, Happened>();
    }

    [Fact]
    public async Task Reactions_that_cause_each_other_are_stopped()
    {
        await using var services = new ServiceCollection().AddMajal(m => m.Module<EchoModule>()).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DomainEvents>().Add(new Happened());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Slice().RunAsync(new Happened(), new SliceContext(scope.ServiceProvider, new ClaimsPrincipal()), TestContext.Current.CancellationToken));

        Assert.Contains("cause each other", error.Message);
    }

    private static async Task<SliceResult> RunAsync<TBehavior>(Slice slice)
        where TBehavior : class, IBehavior
    {
        await using var services = new ServiceCollection().AddMajal(m => m.Behavior<TBehavior>()).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        return await slice.RunAsync(new Happened(), new SliceContext(scope.ServiceProvider, new ClaimsPrincipal()), TestContext.Current.CancellationToken);
    }
}
