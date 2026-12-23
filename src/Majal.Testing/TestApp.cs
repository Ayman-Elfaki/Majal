using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Majal.Testing;

/// <summary>
/// The modules of an application without its host: features run through the pipeline of the real one, with its policies,
/// reactions and rows, on an SQLite file of their own. Time stands still until the test turns the clock, and work in the
/// background waits until the test lets it run.
/// </summary>
public sealed class TestApp<TContext> : IAsyncDisposable
    where TContext : MajalDbContext
{
    private readonly ServiceProvider _services;
    private readonly string _file;
    private readonly Dictionary<Type, EndpointSlice> _endpoints;
    private readonly List<ExpectationException> _failures = [];

    private TestApp(ServiceProvider services, FakeTimeProvider clock, string file)
    {
        (_services, Clock, _file) = (services, clock, file);
        var endpoints = new Endpoints();
        services.GetRequiredService<MajalModules>().Accept(endpoints);
        _endpoints = endpoints.ByRequest;
        services.GetRequiredService<InMemoryRunner>().Failed = (feature, exception) =>
        {
            lock (_failures) _failures.Add(new ExpectationException($"{feature.Name} failed in the background: {exception.Message}", exception));
        };
    }

    public FakeTimeProvider Clock { get; }

    /// <summary>The services of the application. Create a scope for those of one unit of work.</summary>
    public IServiceProvider Services => _services;

    /// <param name="configure">
    /// Sets up what is not as in the application, like <c>majal => majal.Module&lt;SalesModule&gt;()</c> to run only that module and
    /// those it depends on. By default all modules of the context run.
    /// </param>
    /// <param name="services">What takes the place of the real services, like a gateway that the test controls.</param>
    /// <param name="now">What the clock shows; a Monday morning by default.</param>
    public static async Task<TestApp<TContext>> StartAsync(Action<MajalBuilder>? configure = null, Action<IServiceCollection>? services = null, DateTimeOffset? now = null)
    {
        var clock = new FakeTimeProvider(now ?? new DateTimeOffset(2030, 1, 7, 9, 0, 0, TimeSpan.Zero));
        var file = Path.Combine(Path.GetTempPath(), $"majal-test-{Guid.NewGuid():N}.db");
        // What is registered first stays, so these win over the services in the modules.
        var all = new ServiceCollection().AddSingleton<TimeProvider>(clock).AddScoped<Recorder>().AddScoped<IBehavior>(s => s.GetRequiredService<Recorder>());
        services?.Invoke(all);
        all.AddMajal(majal =>
        {
            majal.UseEntityFrameworkCore<TContext>(db => db.UseSqlite($"Data Source={file}"));
            configure?.Invoke(majal);
        });
        var app = new TestApp<TContext>(all.BuildServiceProvider(validateScopes: true), clock, file);
        try
        {
            await using var scope = app._services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreatedAsync();
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Stores what was decided before the test begins. Its events are history: nothing reacts to them, so what would have
    /// followed has to be given too. The timeouts of a workflow do count from now.
    /// </summary>
    public async Task<TState> GivenAsync<TState>(Decision<TState> decision)
        where TState : class
    {
        var given = Given.Accept(decision);
        TState? saved = null;
        var reply = await ActAsync(context =>
        {
            var answer = Repository.Of(typeof(TState)).Save(context.Services, given);
            return answer.IsAccepted(out saved, out var refusal) ? null : refusal;
        });
        return reply.Result is Refused refused ? throw new ExpectationException($"What is given was refused: {Given.Describe(refused)}.") : saved!;
    }

    /// <summary>
    /// Sends the request of an endpoint feature, starts a job, or lets an event happen; whatever features and workflows do
    /// about it before the commit is done. What follows after it waits for <see cref="RunDueWorkAsync"/>.
    /// </summary>
    /// <param name="what">A request, a job or an event.</param>
    /// <param name="user">Who sends the request; nobody by default. Jobs and events are always the application's own.</param>
    public Task<Reply> WhenAsync(object what, ClaimsPrincipal? user = null) => what switch
    {
        IDomainEvent happened => ActAsync(context =>
        {
            context.Service<DomainEvents>().Add(happened);
            return null;
        }),
        IJob job => RunAsync(job),
        _ when _endpoints.TryGetValue(what.GetType(), out var endpoint) => SendAsync(endpoint, what, user ?? new ClaimsPrincipal(new ClaimsIdentity())),
        _ => throw new ArgumentException($"{Expect.NameOf(what.GetType())} is no request, job or event of these modules.", nameof(what)),
    };

    /// <summary>Runs what is due in the background, and what that asks for in turn.</summary>
    /// <exception cref="ExpectationException">Something failed. It runs again when the clock reaches its next attempt.</exception>
    public async Task RunDueWorkAsync()
    {
        await _services.RunDueWorkAsync();
        lock (_failures)
        {
            if (_failures.Count == 0) return;
            var failure = _failures[0];
            _failures.Clear();
            throw failure;
        }
    }

    /// <summary>Lets time pass, and runs what is due by then.</summary>
    /// <remarks>What became due on the way runs at the end of it, so go in steps when the order matters.</remarks>
    public Task AdvanceAsync(TimeSpan time)
    {
        Clock.Advance(time);
        return RunDueWorkAsync();
    }

    /// <summary>The aggregate with this id, which has to be in the state <typeparamref name="TState"/>.</summary>
    public async Task<TState> ThenAsync<TState>(object id)
        where TState : class
    {
        await using var scope = SystemScope();
        return await Repository.Of(typeof(TState)).FindAsync(scope.ServiceProvider, id) switch
        {
            null => throw new ExpectationException($"Expected {Expect.NameOf(typeof(TState))} {id}, but there is none."),
            TState state => state,
            var other => throw new ExpectationException($"Expected {Expect.NameOf(typeof(TState))} {id}, but it is {Expect.NameOf(other.GetType())}."),
        };
    }

    /// <summary>Rows as they are stored, of everybody.</summary>
    public async Task<List<TResult>> RowsAsync<TRow, TResult>(Func<IQueryable<TRow>, IQueryable<TResult>> query)
        where TRow : class, IRow
    {
        await using var scope = SystemScope();
        return await query(scope.ServiceProvider.GetRequiredService<IQueryable<TRow>>()).ToListAsync();
    }

    public Task<List<TRow>> RowsAsync<TRow>()
        where TRow : class, IRow => RowsAsync<TRow, TRow>(static rows => rows);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        using (var connection = new SqliteConnection($"Data Source={_file}")) SqliteConnection.ClearPool(connection);
        File.Delete(_file);
    }

    private AsyncServiceScope SystemScope()
    {
        var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.ActAsSystem();
        return scope;
    }

    private async Task<Reply> SendAsync(EndpointSlice endpoint, object request, ClaimsPrincipal user)
    {
        await using var scope = _services.CreateAsyncScope();
        // As it comes over the wire, so what cannot be read back shows up here.
        var json = JsonSerializer.SerializeToElement(request, request.GetType(), FieldReader.JsonOptions);
        var result = await endpoint.RunAsync(() => Task.FromResult(FieldReader.Create(name => FieldReader.FromObject(json, name))),
            new SliceContext(scope.ServiceProvider, user), CancellationToken.None);
        return ReplyOf(scope.ServiceProvider, result);
    }

    private async Task<Reply> RunAsync(IJob job)
    {
        if (_services.GetRequiredService<BackgroundFeatures>().ThatTake(job.GetType()) is not [var feature])
            throw new ArgumentException($"{Expect.NameOf(job.GetType())} is no job of these modules.", nameof(job));
        Recorder? recorder = null;
        await feature.RunAsync(_services.GetRequiredService<IServiceScopeFactory>(), job, services => recorder = services.GetRequiredService<Recorder>(), CancellationToken.None);
        return recorder!.Reply!;
    }

    private async Task<Reply> ActAsync(Func<SliceContext, Refused?> act)
    {
        await using var scope = SystemScope();
        var result = await new TestSlice().RunAsync(act, new SliceContext(scope.ServiceProvider, new ClaimsPrincipal(new ClaimsIdentity())), CancellationToken.None);
        return ReplyOf(scope.ServiceProvider, result);
    }

    private static Reply ReplyOf(IServiceProvider services, SliceResult result) => new(result, result is Completed ? services.GetRequiredService<DomainEvents>().Raised : []);

    /// <summary>What the test itself does, as a feature, so everything follows from it that would from a real one.</summary>
    private sealed class TestSlice : BackgroundSlice<Func<SliceContext, Refused?>>
    {
        public override string Name => "Test";

        protected internal override Task<SliceResult> HandleAsync(Func<SliceContext, Refused?> input, SliceContext context, CancellationToken cancellationToken) =>
            Task.FromResult<SliceResult>(input(context) is { } refusal ? refusal : new Completed(null));
    }

    /// <summary>Keeps how a job ended, which the background only logs.</summary>
    private sealed class Recorder : IBehavior
    {
        public Reply? Reply { get; private set; }

        public async Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken)
        {
            var result = await next();
            Reply = ReplyOf(context.Services, result);
            return result;
        }
    }

    private sealed class Endpoints : IModuleVisitor
    {
        public Dictionary<Type, EndpointSlice> ByRequest { get; } = [];

        void IModuleVisitor.Endpoint<TSlice>()
        {
            var slice = (EndpointSlice)(object)new TSlice();
            ByRequest.Add(slice.RequestType, slice);
        }
    }
}

/// <summary>The repository of an aggregate whose types only the test's own code knows.</summary>
internal abstract class Repository
{
    public static Repository Of(Type state)
    {
        var aggregate = state.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAggregate<,,>))
            ?? throw new ArgumentException($"{Expect.NameOf(state)} is no aggregate.");
        return (Repository)Activator.CreateInstance(typeof(Repository<,,>).MakeGenericType(aggregate.GetGenericArguments()), BindingFlags.Instance | BindingFlags.Public, null, null, null)!;
    }

    public abstract Decision<TState> Save<TState>(IServiceProvider services, TState state)
        where TState : class;

    public abstract Task<object?> FindAsync(IServiceProvider services, object id);
}

internal sealed class Repository<TAggregate, TId, TRow> : Repository
    where TAggregate : class, IAggregate<TAggregate, TId, TRow>
    where TId : notnull
    where TRow : class, IRow
{
    public override Decision<TState> Save<TState>(IServiceProvider services, TState state)
        where TState : class =>
        services.GetRequiredService<IRepository<TAggregate>>().Save<TAggregate>(new Accepted<TAggregate>((TAggregate)(object)state, []))
            .Then(saved => (Decision<TState>)new Accepted<TState>((TState)(object)saved, []));

    public override async Task<object?> FindAsync(IServiceProvider services, object id) => id is TId own
        ? await services.GetRequiredService<IRepository<TAggregate>>().FindAsync(own)
        : throw new ArgumentException($"{Expect.NameOf(typeof(TAggregate))} has an {typeof(TId).Name}, not {id}.", nameof(id));
}
