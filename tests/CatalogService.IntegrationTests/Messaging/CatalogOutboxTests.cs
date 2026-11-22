using CatalogService.Application;
using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Contracts;
using CatalogService.Infrastructure;
using CatalogService.Infrastructure.Messaging;
using CatalogService.Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;

namespace CatalogService.IntegrationTests.Messaging;

/// <summary>
/// Publisher side against the real SQL Server database: a product change and its event are stored in one transaction,
/// published right after the commit, and kept for a retry when the broker is down.
/// </summary>
public sealed class CatalogOutboxTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly CatalogDatabaseFixture _database;
    private readonly RecordingEventBus _bus = new();
    private readonly ServiceProvider _provider;

    public CatalogOutboxTests(CatalogDatabaseFixture database)
    {
        _database = database;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Retry at once: the tests drive the dispatcher themselves instead of waiting for the relay.
                ["Messaging:Outbox:RetryDelay"] = "00:00:00",
                ["Messaging:Outbox:MaxAttempts"] = "5",
            })
            .Build();

        var services = new ServiceCollection()
            .AddLogging()
            .AddCatalogApplication()
            .AddCatalogInfrastructure(database.ConnectionString)
            .AddCatalogIntegrationEvents(configuration);
        services.RemoveAll<IEventBus>();
        services.AddSingleton<IEventBus>(_bus);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public void Dispose() => _provider.Dispose();

    private async Task<T> InScopeAsync<T>(Func<IProductService, Task<T>> action)
    {
        using var scope = _provider.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IProductService>());
    }

    private async Task<int> CreateProductAsync()
    {
        int categoryId;
        using (var scope = _provider.CreateScope())
        {
            categoryId = (await scope.ServiceProvider.GetRequiredService<ICategoryService>()
                .AddAsync(new CategoryRequest($"cat-{Guid.NewGuid():N}"[..20]), Ct)).Id;
        }

        return (await InScopeAsync(p => p.AddAsync(new ProductRequest("Mug", categoryId, Price: 10m, Amount: 5), Ct))).Id;
    }

    private Task<Domain.Entities.Product> UpdateAsync(int id, string name, decimal price, int? expectedVersion = null) =>
        InScopeAsync(async p =>
        {
            var current = (await p.GetAsync(id, Ct))!;
            return await p.UpdateAsync(id, new ProductRequest(name, current.CategoryId, price, current.Amount), expectedVersion, Ct);
        });

    /// <summary>Outbox rows of the product, oldest first, read straight from the table.</summary>
    private async Task<List<(OutboxMessage Message, ProductUpdated Event)>> OutboxOfAsync(int productId)
    {
        await using var context = _database.CreateContext();
        var rows = await context.OutboxMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync();
        return [.. rows
            .Select(r => r.ToMessage())
            .Select(m => (m, (ProductUpdated)m.ToEvent(CatalogIntegrationEvents.Registry)))
            .Where(x => x.Item2.ProductId == productId)];
    }

    [Fact]
    public async Task ChangingAProduct_StoresTheEventWithTheChange_AndPublishesItRightAfterTheCommit()
    {
        var id = await CreateProductAsync();

        var updated = await UpdateAsync(id, "Big mug", 12.50m);

        var published = Assert.Single(_bus.ProductUpdates(id));
        Assert.Equal(("Big mug", 12.50m, updated.Version), (published.Name, published.Price, published.Version));
        var (message, stored) = Assert.Single(await OutboxOfAsync(id));
        Assert.Equal(published.EventId, stored.EventId);
        Assert.Equal(nameof(ProductUpdated), message.EventType);
        Assert.Equal(OutboxMessageStatus.Processed, message.Status);
    }

    [Fact]
    public async Task CreatingAProduct_OrSavingItUnchanged_PublishesNothing()
    {
        var id = await CreateProductAsync();

        await UpdateAsync(id, "Mug", 10m);

        Assert.Empty(_bus.ProductUpdates(id));
        Assert.Empty(await OutboxOfAsync(id));
    }

    [Fact]
    public async Task AChangeThatLosesAConcurrencyConflict_LeavesNoEvent()
    {
        var id = await CreateProductAsync();
        using var first = _provider.CreateScope();
        using var second = _provider.CreateScope();
        var firstRepository = first.ServiceProvider.GetRequiredService<IProductRepository>();
        var secondRepository = second.ServiceProvider.GetRequiredService<IProductRepository>();
        var firstCopy = (await firstRepository.GetAsync(id, Ct))!;
        var secondCopy = (await secondRepository.GetAsync(id, Ct))!;

        firstCopy.Update("Winner", null, null, firstCopy.CategoryId, 11m, firstCopy.Amount);
        await firstRepository.UpdateAsync(firstCopy, Ct);
        secondCopy.Update("Loser", null, null, secondCopy.CategoryId, 99m, secondCopy.Amount);
        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.UpdateAsync(secondCopy, Ct));

        var (_, stored) = Assert.Single(await OutboxOfAsync(id));
        Assert.Equal("Winner", stored.Name);
        Assert.Equal("Winner", Assert.Single(_bus.ProductUpdates(id)).Name);
    }

    [Fact]
    public async Task WhenTheBrokerIsDown_TheChangeIsSaved_AndTheEventWaitsInTheOutboxUntilItCanBePublished()
    {
        var id = await CreateProductAsync();
        _bus.FailWith = new InvalidOperationException("Service Bus is unreachable");

        var updated = await UpdateAsync(id, "Mug v2", 15m);

        Assert.Equal(15m, (await InScopeAsync(p => p.GetAsync(id, Ct)))!.Price);
        var (pending, _) = Assert.Single(await OutboxOfAsync(id));
        Assert.Equal(OutboxMessageStatus.Pending, pending.Status);
        Assert.Equal(1, pending.Attempts);
        Assert.Contains("unreachable", pending.LastError, StringComparison.Ordinal);

        // The broker is back: the next relay round publishes the waiting event.
        _bus.FailWith = null;
        var published = await _provider.GetRequiredService<OutboxDispatcher>().DispatchAsync(_provider.GetRequiredService<IOutboxStore>(), Ct);

        Assert.True(published >= 1);
        Assert.Equal(updated.Version, Assert.Single(_bus.ProductUpdates(id)).Version);
        Assert.Equal(OutboxMessageStatus.Processed, Assert.Single(await OutboxOfAsync(id)).Message.Status);
    }

    [Fact]
    public async Task EventsOfOneProduct_ArePublishedInTheOrderOfTheChanges_EvenAfterAnOutage()
    {
        var id = await CreateProductAsync();
        _bus.FailWith = new InvalidOperationException("Service Bus is unreachable");
        await UpdateAsync(id, "Mug 1", 11m);
        await UpdateAsync(id, "Mug 2", 12m);
        await UpdateAsync(id, "Mug 3", 13m);
        Assert.Empty(_bus.ProductUpdates(id));

        _bus.FailWith = null;
        await _provider.GetRequiredService<OutboxDispatcher>().DispatchAsync(_provider.GetRequiredService<IOutboxStore>(), Ct);

        Assert.Equal(["Mug 1", "Mug 2", "Mug 3"], _bus.ProductUpdates(id).Select(e => e.Name));
        Assert.Equal([1, 2, 3], _bus.ProductUpdates(id).Select(e => e.Version));
    }

    [Fact]
    public async Task AnEventThatKeepsFailing_IsPoisonedAfterMaxAttempts_AndDoesNotBlockLaterOnes()
    {
        var id = await CreateProductAsync();
        var dispatcher = _provider.GetRequiredService<OutboxDispatcher>();
        var store = _provider.GetRequiredService<IOutboxStore>();
        _bus.FailWith = new InvalidOperationException("still down");
        await UpdateAsync(id, "Mug 1", 11m);                       // attempt 1 right after the commit
        for (var attempt = 2; attempt <= 5; attempt++)              // attempt 5 = MaxAttempts
        {
            await dispatcher.DispatchAsync(store, Ct);
        }

        var (poisoned, _) = Assert.Single(await OutboxOfAsync(id));
        Assert.Equal(OutboxMessageStatus.Poisoned, poisoned.Status);

        _bus.FailWith = null;
        await UpdateAsync(id, "Mug 2", 12m);
        Assert.Equal("Mug 2", Assert.Single(_bus.ProductUpdates(id)).Name);
    }
}
