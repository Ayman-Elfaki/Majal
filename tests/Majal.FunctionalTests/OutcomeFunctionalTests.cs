namespace Majal.FunctionalTests;

[ValueObject<string>]
public readonly partial struct ValidatedCode
{
    public static ValidatedCode Create(string value) =>
        new() { Value = Guard.MaxLength(value, 8, nameof(value), "code_too_long") };
}

public class OutcomeFunctionalTests
{
    [Fact]
    public void Outcome_WorksOnNet10_WithTryGetValueAndMatch()
    {
        Outcome<int> success = 42;
        Assert.True(success.Succeeded);
        Assert.True(success.TryGetValue(out var value));
        Assert.Equal(42, value);
        Assert.Equal(42, success.GetValueOrThrow());
        Assert.Equal("ok:42", success.Match(v => $"ok:{v}", e => e.Code, m => m.Resource));

        Outcome<int> domainFailure = new DomainError("invalid_amount", "Bad amount", DomainErrorKind.Conflict) { Details = 5 };
        Assert.False(domainFailure.Succeeded);
        Assert.False(domainFailure.TryGetValue(out _));
        Assert.Equal("domain:invalid_amount", domainFailure.Match(v => $"ok:{v}", e => $"domain:{e.Code}", m => m.Resource));
        var conflict = Assert.Throws<ConflictException>(() => domainFailure.GetValueOrThrow());
        Assert.Equal("invalid_amount", conflict.Code);
        Assert.Equal(5, conflict.Details);

        Outcome<int> notFound = NotFoundError.For<ValidatedCode>(99);
        Assert.Equal("not_found:ValidatedCode", notFound.Match(v => $"ok:{v}", e => e.Code, m => $"not_found:{m.Resource}"));
        Assert.Throws<NotFoundException>(() => notFound.GetValueOrThrow());
    }

    [Fact]
    public async Task OutcomeTryAndTryAsync_CaptureMajalExceptions()
    {
        var sync = Outcome.Try<int>(() => throw new ForbiddenException("Denied.", "forbidden_action"));
        Assert.IsType<DomainError>(sync.Value);
        Assert.Throws<ForbiddenException>(() => sync.GetValueOrThrow());

        var asyncResult = await Outcome.TryAsync(async () =>
        {
            await Task.Yield();
            return 7;
        });
        Assert.True(asyncResult.Succeeded);
        Assert.Equal(7, asyncResult.GetValueOrThrow());
    }

    [Fact]
    public void GuardCheck_ValidatesWithoutThrowing()
    {
        Assert.Null(Guard.Check.Against(false, "ok"));
        var against = Guard.Check.Against(true, "Broken.", "broken_rule");
        Assert.NotNull(against);
        Assert.Equal("broken_rule", against.Code);

        Assert.Equal("hi", Guard.Check.NotBlank("  hi  ", "Name").GetValueOrThrow());
        Assert.Equal("required", Assert.IsType<DomainError>(Guard.Check.NotBlank(" ", "Name").Value).Code);
        Assert.Equal("too_long", Assert.IsType<DomainError>(Guard.Check.MaxLength("abcdef", 3, "Name").Value).Code);
        Assert.Equal("not_positive", Assert.IsType<DomainError>(Guard.Check.Positive(0, "Qty").Value).Code);
        Assert.Equal("negative", Assert.IsType<DomainError>(Guard.Check.NotNegative(-1m, "Price").Value).Code);
        Assert.Equal("required", Assert.IsType<DomainError>(Guard.Check.NotEmpty(Guid.Empty, "Id").Value).Code);
        Assert.Equal("a@b.com", Guard.Check.Email(" A@B.COM ").GetValueOrThrow());
        Assert.Equal("invalid_email", Assert.IsType<DomainError>(Guard.Check.Email("a@b").Value).Code);
        Assert.Equal("hello-1", Guard.Check.Slug("Hello-1").GetValueOrThrow());
        Assert.Equal("invalid_slug", Assert.IsType<DomainError>(Guard.Check.Slug("bad--slug").Value).Code);
        Assert.Equal("https://example.com/", Guard.Check.Url("https://example.com").GetValueOrThrow());
        Assert.Null(Guard.Check.Url("  ", out var blankUrl));
        Assert.Null(blankUrl);
        Assert.Equal("invalid_url", Guard.Check.Url("not-a-url", out _ )?.Code);
        Assert.Equal(OrderStatus.Open, Guard.Check.Defined(OrderStatus.Open, "Status").GetValueOrThrow());
        Assert.Equal("invalid", Assert.IsType<DomainError>(Guard.Check.Defined((OrderStatus)999, "Status").Value).Code);
    }

    [Fact]
    public void ValueObject_TryCreate_ReturnsOutcomeWithoutThrowing()
    {
        var valid = ValidatedCode.TryCreate("  ABC  ");
        Assert.True(valid.Succeeded);
        Assert.Equal("ABC", valid.GetValueOrThrow().Value);

        var invalid = ValidatedCode.TryCreate("TOO-LONG-CODE");
        Assert.False(invalid.Succeeded);
        var error = Assert.IsType<DomainError>(invalid.Value);
        Assert.Equal("code_too_long", error.Code);
    }

    [Fact]
    public void StateMachine_TryTransitionTo_ReturnsOutcomeWithoutThrowing()
    {
        var ok = OrderStatus.Open.TryTransitionTo(OrderStatus.Paid);
        Assert.True(ok.Succeeded);
        Assert.Equal(OrderStatus.Paid, ok.GetValueOrThrow());

        var same = OrderStatus.Paid.TryTransitionTo(OrderStatus.Paid);
        Assert.True(same.Succeeded);
        Assert.Equal(OrderStatus.Paid, same.GetValueOrThrow());

        var invalid = OrderStatus.Canceled.TryTransitionTo(OrderStatus.Paid);
        Assert.False(invalid.Succeeded);
        var error = Assert.IsType<DomainError>(invalid.Value);
        Assert.Equal(OrderStatusTransitions.InvalidTransitionCode, error.Code);
        Assert.NotNull(error.Details);
    }

    [Fact]
    public async Task OutcomeCombinators_TransformChainAndFallback()
    {
        Outcome<int> ok = 10;
        Outcome<int> domainErr = new DomainError("bad", "Bad input.", DomainErrorKind.Rule);
        Outcome<int> notFound = NotFoundError.For<ValidatedCode>(5);

        Assert.False(ok.Failed);
        Assert.True(domainErr.Failed);
        Assert.True(notFound.Failed);

        var tapped = 0;
        Assert.Equal(20, ok.Tap(v => tapped = v).Map(v => v * 2).GetValueOrThrow());
        Assert.Equal(10, tapped);

        Assert.Equal(10, domainErr.Tap(_ => tapped = 99).GetValueOrDefault(10));
        Assert.Equal(10, tapped);
        Assert.Equal(77, notFound.GetValueOrElse(() => 77));

        var bound = ok.Bind<string>(v => v > 5 ? $"n={v}" : new DomainError("small", "Too small."));
        Assert.Equal("n=10", bound.GetValueOrThrow());
        Assert.IsType<DomainError>(domainErr.Bind<string>(v => $"n={v}").Value);
        Assert.IsType<NotFoundError>(notFound.Bind<string>(v => $"n={v}").Value);

        var mappedAsync = await ok.MapAsync(async v =>
        {
            await Task.Yield();
            return v + 5;
        });
        Assert.Equal(15, mappedAsync.GetValueOrThrow());

        var boundAsync = await ok.BindAsync(async v =>
        {
            await Task.Yield();
            return new Outcome<string>($"ok:{v}");
        });
        Assert.Equal("ok:10", boundAsync.GetValueOrThrow());

        var chained = await Task.FromResult(ok)
            .MapAsync(v => v * 3)
            .BindAsync(v => new Outcome<int>(v + 1))
            .MapAsync(async v =>
            {
                await Task.Yield();
                return $"final:{v}";
            })
            .BindAsync(async s =>
            {
                await Task.Yield();
                return new Outcome<string>(s.ToUpperInvariant());
            });
        Assert.Equal("FINAL:31", chained.GetValueOrThrow());

        var propagated = await Task.FromResult(domainErr)
            .MapAsync(v => v * 3)
            .BindAsync(v => new Outcome<int>(v + 1));
        Assert.True(propagated.Failed);
        Assert.Equal("bad", Assert.IsType<DomainError>(propagated.Value).Code);
    }
}
