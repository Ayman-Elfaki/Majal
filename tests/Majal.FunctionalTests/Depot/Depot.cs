using Microsoft.EntityFrameworkCore;

namespace Majal.FunctionalTests.Depot;

/// <summary>A small module whose work happens in the background, which writes a note of all it does.</summary>
[Module("depot")]
public sealed partial class DepotModule;

[Include<DepotModule>]
public sealed class DepotDb(DbContextOptions<DepotDb> options) : MajalDbContext(options);

[Id]
public readonly partial record struct ParcelId;

[Id]
public readonly partial record struct ItemId;

[Id]
public readonly partial record struct NoteId;

[ValueObject<string>]
public sealed partial record Label
{
    [Rule]
    private static Refused? HasText(string value) => value.Length > 0 ? null : new Refused("label_empty", "A label needs a text.");
}

[Entity]
public sealed partial record Item(ItemId Id, Label Label, int Count);

[Aggregate]
public closed partial record Parcel
{
    public ParcelId Id { get; private init; }

    public Label Label { get; private init; }

    [Factory]
    public static Decision<Packed> Pack(Label label, EntityList<Item> items) => Start.Packed(ParcelId.New(), label, items).Raise(p => new ParcelPacked(p.Id, label, items, null));

    [State("packed")]
    public sealed partial record Packed : Parcel
    {
        public EntityList<Item> Items { get; private init; }

        [Transition]
        public Decision<Sent> Send() => Become.Sent().Raise(new ParcelSent(Id, Label));

        [Transition]
        public Decision<Packed> Relabel(Label label) => Stay(this with { Label = label });
    }

    [State("sent")]
    public sealed partial record Sent : Parcel;
}

public abstract record ParcelEvent(ParcelId Parcel) : IDomainEvent;

public sealed record ParcelSent(ParcelId Parcel, Label Label) : ParcelEvent(Parcel);

/// <summary>An event with everything in it that a message can hold.</summary>
public sealed record ParcelPacked(ParcelId Parcel, Label Label, EntityList<Item> Items, DateTimeOffset? Due) : IDomainEvent;

[Aggregate]
public sealed partial record Note
{
    public NoteId Id { get; private init; }

    public string Text { get; private init; }

    [Factory]
    public static Decision<Note> Write(string text) => text == "refuse this" ? Refuse("no", "Not this.") : Start.New(NoteId.New(), text);
}

[Id]
public readonly partial record struct StampId;

/// <summary>There is one for each label, however many are asked for at once.</summary>
[Aggregate, Unique(nameof(Stamp.Label))]
public sealed partial record Stamp
{
    public StampId Id { get; private init; }

    public Label Label { get; private init; }

    public int Count { get; private init; }

    [Factory]
    public static Decision<Stamp> First(Label label) => Start.New(StampId.New(), label, 1);

    [Transition]
    public Decision<Stamp> Again() => Stay(this with { Count = Count + 1 });
}

public sealed record StampOf(Label Label) : ISpecification<StampRow>
{
    public System.Linq.Expressions.Expression<Func<StampRow, bool>> Where => row => row.Label == Label;
}

[Feature]
public static partial class UseStamp
{
    [Post("/stamps"), Public]
    public sealed record Request(Label Label, bool Looks);

    [Handle]
    private static void Handle(Request request, IJobs jobs) => jobs.Enqueue(new CountStamp.Input(request.Label, request.Looks));
}

/// <summary>Goes on with the stamp or starts it. One that does not look can only start another.</summary>
[Feature]
public static partial class CountStamp
{
    [Job]
    public sealed partial record Input(Label Label, bool Looks);

    [Handle]
    private static async Task<Decision<Stamp>> Handle(Input input, [Load<StampOf>] Stamp? stamp, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync($"stamp {input.Label.Value}", services);
        return stamp is null || !input.Looks ? Stamp.First(input.Label) : stamp.Again();
    }
}

/// <summary>Lets a test step into a handler, and counts how often each one ran.</summary>
public sealed class Trouble
{
    private readonly List<string> _runs = [];

    public Func<string, IServiceProvider, Task> OnRun { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>The text of a request after whose commit a behavior fails.</summary>
    public string? FailsAfter { get; set; }

    /// <summary>What the payment gateway answers; <see langword="null"/> when it does not.</summary>
    public GatewayAnswer? Gateway { get; set; } = GatewayAnswer.Unpaid;

    /// <summary>Whether the application stops working between commit and publishing.</summary>
    public bool ForgetsToPublish { get; set; }

    public int Runs(string name)
    {
        lock (_runs) return _runs.Count(r => r == name);
    }

    public Task RunAsync(string name, IServiceProvider services)
    {
        lock (_runs) _runs.Add(name);
        return OnRun(name, services);
    }
}

[Feature]
public static partial class PackParcel
{
    [Post("/parcels"), Public]
    public sealed record Request(Label Label, bool Refuse = false);

    [Handle]
    private static async Task<Decision<Parcel.Packed>> Handle(Request request, IJobs jobs, Trouble trouble, IServiceProvider services)
    {
        jobs.Enqueue(new WriteNote.Input($"asked {request.Label.Value}"));
        await trouble.RunAsync($"pack {request.Label.Value}", services);
        var parcel = Parcel.Pack(request.Label, [new Item(ItemId.New(), Label.Create("pen"), 2), new Item(ItemId.New(), Label.Create("ink"), 1)]);
        return request.Refuse ? new Refused("no", "Not today.") : parcel;
    }
}

[Feature]
public static partial class RelabelParcel
{
    [Post("/parcels/{parcel}/label"), Public]
    public sealed record Request(ParcelId Parcel, Label Label);

    [Handle]
    private static async Task<Decision<Parcel.Packed>> Handle(Request request, [Load] Parcel.Packed parcel, IJobs jobs, Trouble trouble, IServiceProvider services)
    {
        jobs.Enqueue(new WriteNote.Input($"relabeled {request.Label.Value}"));
        await trouble.RunAsync($"relabel {request.Label.Value}", services);
        return parcel.Relabel(request.Label);
    }
}

[Feature]
public static partial class RemindLater
{
    [Post("/reminders"), Public]
    public sealed record Request(string Text, int Milliseconds);

    [Handle]
    private static void Handle(Request request, IJobs jobs) => jobs.Schedule(new WriteNote.Input(request.Text), TimeSpan.FromMilliseconds(request.Milliseconds));
}

[Feature]
public static partial class ListParcel
{
    [On<ParcelPacked>]
    private static async Task<Decision<Note>> Handle(ParcelPacked packed, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync($"list {packed.Label.Value}", services);
        return Note.Write($"listed {packed.Label.Value}: {string.Join(", ", packed.Items.Select(i => $"{i.Count} {i.Label.Value}"))}");
    }
}

/// <summary>Raises an event and asks for a job while it is background work itself.</summary>
[Feature]
public static partial class SendParcel
{
    [On<ParcelPacked>]
    private static async Task<Decision<Parcel.Sent>> Handle(ParcelPacked packed, [Load(Id = "Parcel")] Parcel.Packed parcel, IJobs jobs, Trouble trouble, IServiceProvider services)
    {
        jobs.Enqueue(new WriteNote.Input($"asked by sending {packed.Label.Value}"));
        await trouble.RunAsync($"send {packed.Label.Value}", services);
        return parcel.Send();
    }
}

[Feature]
public static partial class NoteSent
{
    [On<ParcelSent>]
    private static async Task<Decision<Note>> Handle(ParcelSent sent, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync("note sent", services);
        return Note.Write(sent.Parcel.Value == Guid.Empty ? "sent nothing" : $"sent {sent.Label.Value}");
    }
}

[Feature]
public static partial class WriteNote
{
    [Job]
    public sealed partial record Input(string Text);

    [Handle]
    private static async Task<Decision<Note>> Handle(Input input, Trouble trouble, IServiceProvider services)
    {
        await trouble.RunAsync(input.Text, services);
        return Note.Write(input.Text);
    }
}

[Feature]
public static partial class Tick
{
    [Job(Cron = "*/2 * * * * *")]
    public sealed partial record Input;

    [Handle]
    private static Decision<Note> Handle(Input input) => Note.Write("tick");
}

/// <summary>A plug-in that fails when all is stored.</summary>
public sealed class FailsAfterwards(Trouble trouble) : IBehavior
{
    public async Task<SliceResult> InvokeAsync(ISlice slice, SliceContext context, Func<Task<SliceResult>> next, CancellationToken cancellationToken)
    {
        var result = await next();
        return slice.Name == trouble.FailsAfter ? throw new InvalidOperationException("Too late.") : result;
    }
}
