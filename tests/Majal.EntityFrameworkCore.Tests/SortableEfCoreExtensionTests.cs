using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Majal.EntityFrameworkCore.Tests;

public class SortableEfCoreExtensionTests
{
    [Fact]
    public async Task ReorderAsync_PersistsSortOrdersMatchingSuppliedOrder_WithoutLoadingEntitiesFirst()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;

        int firstId, secondId, thirdId;
        using (var context = new TestDbContext(options))
        {
            context.Database.EnsureCreated();

            var first = Todo.Create("First", 0);
            var second = Todo.Create("Second", 1);
            var third = Todo.Create("Third", 2);
            context.Todos.AddRange(first, second, third);
            context.SaveChanges();

            firstId = first.Id;
            secondId = second.Id;
            thirdId = third.Id;
        }

        using (var context = new TestDbContext(options))
        {
            await context.Todos.ReorderAsync([thirdId, firstId, secondId], TestContext.Current.CancellationToken);
        }

        using var readContext = new TestDbContext(options);
        var todos = readContext.Todos.ToDictionary(t => t.Id, t => t.SortOrder);

        Assert.Equal(0, todos[thirdId]);
        Assert.Equal(1, todos[firstId]);
        Assert.Equal(2, todos[secondId]);
    }

    [Fact]
    public async Task ReorderAsync_DoesNotRequireChangeTracking()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;

        int id;
        using (var context = new TestDbContext(options))
        {
            context.Database.EnsureCreated();
            var todo = Todo.Create("Only", 0);
            context.Todos.Add(todo);
            context.SaveChanges();
            id = todo.Id;
        }

        using var context2 = new TestDbContext(options);
        await context2.Todos.ReorderAsync([id], TestContext.Current.CancellationToken);

        Assert.Empty(context2.ChangeTracker.Entries());
    }

    [Fact]
    public async Task ReorderAsync_IssuesOneUpdate_PlusOneForUnlistedRows()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int firstId, secondId, thirdId;
        using (var setupContext =
               new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options))
        {
            setupContext.Database.EnsureCreated();

            var first = Todo.Create("First", 0);
            var second = Todo.Create("Second", 1);
            var third = Todo.Create("Third", 2);
            setupContext.Todos.AddRange(first, second, third);
            setupContext.SaveChanges();

            firstId = first.Id;
            secondId = second.Id;
            thirdId = third.Id;
        }

        var counter = new NonQueryCommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        using var context = new TestDbContext(options);
        await context.Todos.ReorderAsync([thirdId, firstId, secondId], TestContext.Current.CancellationToken);

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task ReorderAsync_GeneratesExpectedSql()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int firstId, secondId, thirdId;
        using (var setupContext =
               new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options))
        {
            setupContext.Database.EnsureCreated();

            var first = Todo.Create("First", 0);
            var second = Todo.Create("Second", 1);
            var third = Todo.Create("Third", 2);
            setupContext.Todos.AddRange(first, second, third);
            setupContext.SaveChanges();

            firstId = first.Id;
            secondId = second.Id;
            thirdId = third.Id;
        }

        var capture = new SqlCapturingInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(capture)
            .Options;

        using var context = new TestDbContext(options);
        await context.Todos.ReorderAsync([thirdId, firstId, secondId], TestContext.Current.CancellationToken);

        var expectedSql =
            """
            UPDATE "Todos" AS "t"
            SET "SortOrder" = CASE
                WHEN "t"."Id" = @value THEN @value5
                WHEN "t"."Id" = @value2 THEN @value3
                ELSE @value4
            END
            WHERE "t"."Id" IN (@batchIds1, @batchIds2, @batchIds3)
            """;

        Assert.Equal(NormalizeLineEndings(expectedSql), NormalizeLineEndings(capture.CommandText!));
        Assert.Equal([thirdId, 0, firstId, 1, 2, thirdId, firstId, secondId], capture.ParameterValues);

        static string NormalizeLineEndings(string text) => text.Replace("\r\n", "\n");
    }

    [Fact]
    public async Task ReorderAsync_ThrowsOnDuplicateIds()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var counter = new NonQueryCommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        await Assert.ThrowsAsync<ArgumentException>(
            () => context.Todos.ReorderAsync([1, 2, 1], TestContext.Current.CancellationToken));

        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task ReorderAsync_ThrowsOnNullIdForReferenceTypeId()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;

        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        await Assert.ThrowsAsync<ArgumentException>(
            () => context.TaggedTodos.ReorderAsync(["a", null!, "b"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReorderAsync_ThrowsOnNullSource()
    {
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => SortableEfCoreExtensions.ReorderAsync<Todo, int>(null!, [1], TestContext.Current.CancellationToken));

        Assert.Equal("source", exception.ParamName);
    }

    [Fact]
    public async Task ReorderAsync_ThrowsOnNullIdsInOrder()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;

        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => context.Todos.ReorderAsync((IReadOnlyList<int>)null!, TestContext.Current.CancellationToken));

        Assert.Equal("idsInOrder", exception.ParamName);
    }

    [Fact]
    public async Task ReorderAsync_AtBatchThreshold_IssuesOneUpdate_PlusOneForUnlistedRows()
    {
        const int count = 1000;

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int[] ids;
        using (var setupContext =
               new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options))
        {
            setupContext.Database.EnsureCreated();

            var todos = Enumerable.Range(0, count)
                .Select(i => Todo.Create($"Todo {i}", i))
                .ToArray();
            setupContext.Todos.AddRange(todos);
            setupContext.SaveChanges();

            ids = [.. todos.Select(t => t.Id)];
        }

        // Reverse the order so every sort order actually changes.
        var idsInOrder = ids.Reverse().ToArray();

        var counter = new NonQueryCommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        using var context = new TestDbContext(options);
        await context.Todos.ReorderAsync(idsInOrder, TestContext.Current.CancellationToken);

        Assert.Equal(2, counter.Count);

        using var readContext = new TestDbContext(options);
        var sortOrders = readContext.Todos.ToDictionary(t => t.Id, t => t.SortOrder);

        Assert.Equal(0, sortOrders[idsInOrder[0]]);
        Assert.Equal((int)(count / 2), sortOrders[idsInOrder[count / 2]]);
        Assert.Equal((int)(count - 1), sortOrders[idsInOrder[^1]]);
    }

    [Fact]
    public async Task ReorderAsync_AboveBatchThreshold_IssuesMultipleUpdateStatementsWithAbsoluteSortOrders()
    {
        const int count = 2500;

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int[] ids;
        using (var setupContext =
               new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options))
        {
            setupContext.Database.EnsureCreated();

            var todos = Enumerable.Range(0, count)
                .Select(i => Todo.Create($"Todo {i}", i))
                .ToArray();
            setupContext.Todos.AddRange(todos);
            setupContext.SaveChanges();

            ids = [.. todos.Select(t => t.Id)];
        }

        var idsInOrder = ids.Reverse().ToArray();

        var counter = new NonQueryCommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        using var context = new TestDbContext(options);
        await context.Todos.ReorderAsync(idsInOrder, TestContext.Current.CancellationToken);

        // 2500 ids exceeds the 1000 default threshold, so it splits into 1000/1000/500 batches.
        Assert.Equal(4, counter.Count);

        using var readContext = new TestDbContext(options);
        var sortOrders = readContext.Todos.ToDictionary(t => t.Id, t => t.SortOrder);

        for (var i = 0; i < idsInOrder.Length; i++)
        {
            Assert.Equal((int)i, sortOrders[idsInOrder[i]]);
        }
    }

    private sealed class SqlCapturingInterceptor : DbCommandInterceptor
    {
        public string? CommandText { get; private set; }
        public IReadOnlyList<object?> ParameterValues { get; private set; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (CommandText is null)
            {
                CommandText = command.CommandText;
                ParameterValues = [.. command.Parameters.Cast<DbParameter>().Select(p => p.Value)];
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class NonQueryCommandCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task ReorderAsync_MovesUnlistedRowsAfterTheListedOnes_KeepingThemUnique()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var db = new TestDbContext(options);
        db.Database.EnsureCreated();
        var a = Todo.Create("a", 0);
        var b = Todo.Create("b", 1);
        var c = Todo.Create("c", 2);
        db.Todos.AddRange(a, b, c);
        db.SaveChanges();

        await db.Todos.ReorderAsync([c.Id], TestContext.Current.CancellationToken);

        using var read = new TestDbContext(options);
        Assert.Equal(["c", "a", "b"], read.Todos.OrderBy(t => t.SortOrder).Select(t => t.Title).ToList());
        var orders = read.Todos.Select(t => t.SortOrder).ToList();
        Assert.Equal(orders.Count, orders.Distinct().Count());
    }

    [Fact]
    public async Task ReorderAsync_RespectsCustomBatchSize_AndRejectsNonPositiveBatchSize()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int[] ids;
        using (var setup = new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options))
        {
            setup.Database.EnsureCreated();
            var todos = Enumerable.Range(0, 5).Select(i => Todo.Create($"Todo {i}", i)).ToArray();
            setup.Todos.AddRange(todos);
            setup.SaveChanges();
            ids = [.. todos.Select(t => t.Id)];
        }

        var counter = new NonQueryCommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(counter)
            .Options;

        using var db = new TestDbContext(options);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => db.Todos.ReorderAsync(ids, batchSize: 0, TestContext.Current.CancellationToken));

        var reversed = ids.Reverse().ToArray();
        await db.Todos.ReorderAsync(reversed, batchSize: 2, TestContext.Current.CancellationToken);

        // 5 items with batchSize 2: 1 shift update + 3 batch updates (2, 2, 1) = 4 updates.
        Assert.Equal(4, counter.Count);

        using var read = new TestDbContext(options);
        var sortOrders = read.Todos.ToDictionary(t => t.Id, t => t.SortOrder);
        for (var i = 0; i < reversed.Length; i++) Assert.Equal(i, sortOrders[reversed[i]]);
    }
}
