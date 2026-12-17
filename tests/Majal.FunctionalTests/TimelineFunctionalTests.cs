namespace Majal.FunctionalTests;

[Entity, Timeline]
public partial class Booking
{
    public static Booking Make(DateTimeOffset at)
    {
        var booking = new Booking();
        booking.Log(at, "made", actor: "Sara");
        return booking;
    }

    public static Booking Blank() => new();

    public void Cancel(DateTimeOffset at, string reason) => Log(at, "canceled", reason);

    public void Confirm(DateTimeOffset at, Actor by) => Log(at, "confirmed", by);

    public void Expire(DateTimeOffset at) => Log(at, "expired", Actor.SystemAs("expiry-job"), "unpaid");
}

public class TimelineFunctionalTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Log_AppendsInOrder_AndReplacesTheList()
    {
        var booking = Booking.Make(Start);
        var before = booking.Timeline;

        booking.Cancel(Start.AddHours(1), "weather");

        Assert.Single(before);
        Assert.Equal(
            [new TimelineEntry(Start, "made", actor: "Sara"), new TimelineEntry(Start.AddHours(1), "canceled", "weather")],
            booking.Timeline);
        Assert.IsAssignableFrom<ITimelined>(booking);
    }

    [Fact]
    public void Log_WithAnActor_KeepsTheirIdBesideTheirName()
    {
        var sara = Guid.Parse("0196b0d0-0000-7000-8000-000000000001");
        var booking = Booking.Blank();

        booking.Confirm(Start, Actor.Of("Sara", sara));
        booking.Expire(Start.AddDays(1));

        Assert.Equal(
            [new TimelineEntry(Start, "confirmed", actor: "Sara", actorId: sara.ToString()),
             new TimelineEntry(Start.AddDays(1), "expired", "unpaid", "expiry-job", isSystem: true)],
            booking.Timeline);
    }

    [Fact]
    public void Actors_AreValues()
    {
        var id = Guid.NewGuid();

        Assert.Equal(Actor.Of("Sara", id), Actor.Of(" Sara ", id));
        Assert.Equal(Actor.Of("Sara", "42"), Actor.Of("Sara", 42));
        Assert.NotEqual(Actor.Of("Sara", id), Actor.Of("Sara"));
        Assert.True(Actor.System.IsSystem);
        Assert.Null(Actor.System.Id);
        Assert.Equal("required", Assert.Throws<DomainException>(() => Actor.Of(" ")).Code);
    }

    [Fact]
    public void EntriesStoredBeforeActorIds_StillRead()
    {
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        var entry = System.Text.Json.JsonSerializer.Deserialize<TimelineEntry>(
            """{"at":"2026-01-01T09:00:00+00:00","event":"made","note":null,"actor":"Sara"}""", options);

        Assert.Equal(new TimelineEntry(Start, "made", actor: "Sara"), entry);
    }

    [Fact]
    public void ANewEntity_HasAnEmptyTimeline() => Assert.Empty(Booking.Blank().Timeline);

    [Fact]
    public void AnEntry_NeedsAnEventName() =>
        Assert.Equal("required", Assert.Throws<DomainException>(() => new TimelineEntry(Start, " ")).Code);

    [Fact]
    public void Entries_RoundTripThroughJson()
    {
        var entry = new TimelineEntry(Start, "made", "note", "Sara", "42", isSystem: true);
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        var json = System.Text.Json.JsonSerializer.Serialize(entry, options);

        Assert.Equal(entry, System.Text.Json.JsonSerializer.Deserialize<TimelineEntry>(json, options));
    }
}

public class LikePatternFunctionalTests
{
    [Theory]
    [InlineData(" 50% off ", "%50\\% off%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData("c:\\temp", "%c:\\\\temp%")]
    public void Contains_EscapesTheWildcards(string term, string pattern) =>
        Assert.Equal(pattern, LikePattern.Contains(term));

    [Fact]
    public void StartsWith_AndEndsWith_AnchorOneSide()
    {
        Assert.Equal("ab%", LikePattern.StartsWith("ab"));
        Assert.Equal("%ab", LikePattern.EndsWith("ab"));
    }
}
