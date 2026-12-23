using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Majal.FunctionalTests.Fit;

public abstract class PagingTests(VenueApp venue)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> SeedAsync(int count)
    {
        var prefix = $"P{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        Assert.Null(await venue.AsSystem(async s =>
        {
            for (var i = 0; i < count; i++)
            {
                // Every amount is there twice, so only the id tells them apart. As texts, 10 would come before 9.
                var coupon = Coupon.Create(CouponCode.Create($"{prefix}-{i:00}"), new Discount(DiscountKind.Amount, 7.5m + i / 2, null), null,
                    new Sessions([], [], []), new Period(DateTimeOffset.UnixEpoch.AddDays(i), null), null);
                Assert.True(s.GetRequiredService<IRepository<Coupon>>().Save(coupon).IsAccepted(out _, out _));
            }

            return await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
        }));
        return prefix;
    }

    private Task<Answer<Page<string>>> PageAsync(string prefix, PageRequest page, Func<RowOrder<CouponRow>, RowOrder<CouponRow>> order) => venue.AsSystem(s =>
        s.GetRequiredService<IQueryable<CouponRow>>().Where(r => r.Code.Value.StartsWith(prefix)).ToPageAsync(page, order, r => r.Code.Value, Ct));

    private async Task<List<string>> WalkAsync(string prefix, int size, Func<RowOrder<CouponRow>, RowOrder<CouponRow>> order)
    {
        var (all, pages) = (new List<string>(), new List<Page<string>>());
        string? after = null;
        do
        {
            var page = Assert.IsType<Page<string>>((await PageAsync(prefix, new PageRequest(After: after, Size: size), order)).Value);
            all.AddRange(page.Items);
            pages.Add(page);
            after = page.End;
        }
        while (after is not null);

        // The way back shows the same pages.
        for (var i = pages.Count - 1; i > 0; i--)
        {
            var page = Assert.IsType<Page<string>>((await PageAsync(prefix, new PageRequest(Before: pages[i].Start, Size: size), order)).Value);
            Assert.Equal(pages[i - 1].Items, page.Items);
        }

        Assert.Null(pages[0].Start);
        return [.. all.Select(code => code[(prefix.Length + 1)..])];
    }

    [Fact]
    public async Task Pages_cover_every_row_once_in_any_order()
    {
        var prefix = await SeedAsync(7);
        List<string> rising = ["00", "01", "02", "03", "04", "05", "06"];
        List<string> falling = [.. Enumerable.Reverse(rising)];

        Assert.Equal(rising, (await WalkAsync(prefix, 3, o => o)).Order());
        Assert.Equal(rising, await WalkAsync(prefix, 2, o => o.Ascending(r => r.Discount.Value).Ascending(r => r.Code)));
        Assert.Equal(falling, await WalkAsync(prefix, 3, o => o.Descending(r => r.Discount.Value).Descending(r => r.Code)));
        Assert.Equal(["01", "00", "03", "02", "05", "04", "06"], await WalkAsync(prefix, 2, o => o.Ascending(r => r.Discount.Value).Descending(r => r.Code)));
        Assert.Equal(rising, (await WalkAsync(prefix, 7, o => o.Ascending(r => r.Discount.Kind))).Order());
        Assert.Equal(rising, await WalkAsync(prefix, 3, o => o.Ascending(r => r.Period.From ?? DateTimeOffset.MinValue)));
    }

    [Fact]
    public async Task A_wrong_request_says_what_is_wrong()
    {
        var prefix = await SeedAsync(3);
        var first = Assert.IsType<Page<string>>((await PageAsync(prefix, new PageRequest(Size: 1), o => o)).Value);

        Assert.Equal("page_size", await CodeOf(new PageRequest(Size: 0), o => o));
        Assert.Equal("page_size", await CodeOf(new PageRequest(Size: PageRequest.MaxSize + 1), o => o));
        Assert.Equal("two_cursors", await CodeOf(new PageRequest(first.End, first.End), o => o));
        foreach (var cursor in new[] { "", "x", "!!!", "bnVsbA", "WzFd" }) Assert.Equal("cursor", await CodeOf(new PageRequest(cursor), o => o));
        // Made for pages in another order.
        Assert.Equal("cursor", await CodeOf(new PageRequest(first.End), o => o.Ascending(r => r.Code)));

        async Task<string> CodeOf(PageRequest page, Func<RowOrder<CouponRow>, RowOrder<CouponRow>> order) => Assert.IsType<Invalid>((await PageAsync(prefix, page, order)).Value).Code;
    }

    [Fact]
    public async Task A_key_that_can_be_null_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => PageAsync("", new PageRequest(), o => o.Ascending(r => r.MaxUses)));
        await Assert.ThrowsAsync<ArgumentException>(() => PageAsync("", new PageRequest(), o => o.Ascending(r => r.CreatedBy)));
        // C# takes the word of the !, but the database still has nulls there.
        await Assert.ThrowsAsync<ArgumentException>(() => PageAsync("", new PageRequest(), o => o.Ascending(r => r.MaxUses!.Value)));
        await Assert.ThrowsAsync<ArgumentException>(() => PageAsync("", new PageRequest(), o => o.Ascending(r => r.Discount.AtMost!.Value)));
        await Assert.ThrowsAsync<ArgumentException>(() => PageAsync("", new PageRequest(), o => o.Ascending(r => -r.MaxUses!.Value)));
        await PageAsync("", new PageRequest(), o => o.Ascending(r => r.MaxUses ?? 0));
    }

    [Fact]
    public async Task An_endpoint_pages_what_the_caller_may_see()
    {
        var branch = BranchId.New();
        Assert.Null(await venue.AsSystem(async s =>
        {
            foreach (var at in new[] { branch, branch, branch, BranchId.New() })
                s.GetRequiredService<IRepository<Order>>().Save(Order.Place(at, null, InvoiceId.New(), null, [new OrderItem(ItemId.New(), "Tea", Money.Create(3), 1)])).IsAccepted(out _, out _);
            return await s.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
        }));
        var client = venue.As("nora", ("branch", $"{branch}"));

        var page = await client.GetFromJsonAsync<JsonElement>("/orders?size=2", Ct);
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        page = await client.GetFromJsonAsync<JsonElement>($"/orders?size=2&after={page.GetProperty("end").GetString()}", Ct);
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        Assert.Equal(1, page.GetProperty("items")[0].GetProperty("items").GetInt32());
        page = await client.GetFromJsonAsync<JsonElement>($"/orders?size=1&before={page.GetProperty("start").GetString()}", Ct);
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        Assert.Equal(3, (await client.GetFromJsonAsync<JsonElement>("/orders", Ct)).GetProperty("items").GetArrayLength());
        foreach (var wrong in new[] { "size=0", "size=many", "size=", "after=x", "before=x" })
            Assert.Equal((HttpStatusCode.BadRequest, wrong[..wrong.IndexOf('=')]), await WrongFieldAsync($"/orders?{wrong}"));

        async Task<(HttpStatusCode, string)> WrongFieldAsync(string address)
        {
            using var response = await client.GetAsync(address, Ct);
            return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors")[0].GetProperty("field").GetString()!);
        }
    }
}
