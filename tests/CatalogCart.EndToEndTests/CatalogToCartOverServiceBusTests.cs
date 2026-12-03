using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Azure.Messaging.ServiceBus;
using CatalogService.Application;
using CatalogService.Application.Abstractions;
using CatalogService.Contracts;
using CatalogService.Infrastructure;
using CatalogService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RestAPIPlus.Tests;
using Shop.BuildingBlocks;

namespace CatalogCart.EndToEndTests;

/// <summary>
/// Runs only when a Service Bus is reachable: set SHOP_SERVICEBUS_CONNECTION_STRING, for example to the local emulator
/// (docker-compose.yml, see docs/en/08-catalog-cart-integration.md). Skipped otherwise.
/// </summary>
public sealed class ServiceBusFactAttribute : FactAttribute
{
    public const string ConnectionStringVariable = "SHOP_SERVICEBUS_CONNECTION_STRING";

    public ServiceBusFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Skip = $"Set {ConnectionStringVariable} to run against Azure Service Bus or its emulator.";
        }
    }

    public static string? ConnectionString => Environment.GetEnvironmentVariable(ConnectionStringVariable);
}

/// <summary>The real Cart API listening to the catalog topic through subscription <c>cart-tests</c>.</summary>
public sealed class CartOverServiceBusFactory : WebApplicationFactory<Program>
{
    public const string TopicName = "catalog-events";
    public const string SubscriptionName = "cart-tests";

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"cart-e2e-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Cart", $"Filename={_databasePath}");
        builder.UseSetting("Messaging:Transport", "AzureServiceBus");
        builder.UseSetting("Messaging:AzureServiceBus:ConnectionString", ServiceBusFactAttribute.ConnectionString);
        builder.UseSetting("Messaging:AzureServiceBus:TopicName", TopicName);
        builder.UseSetting("Messaging:AzureServiceBus:SubscriptionName", SubscriptionName);

        // Short back-off so the five deliveries before the dead-letter queue fit into a test.
        builder.UseSetting("Messaging:AzureServiceBus:RetryDelay", "00:00:00.200");
        builder.UseTestJwt();
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.WithRoles(TestJwt.StoreCustomer);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        foreach (var file in new[] { _databasePath, Path.ChangeExtension(_databasePath, null) + "-log.db" })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // A temp file left behind is harmless.
            }
        }

        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// The publisher side as the Catalog Service composes it (application, SQL Server with the outbox, Service Bus
/// publisher) on a throw-away database, and the Cart API as the listener.
/// </summary>
#pragma warning disable CA1001 // xUnit disposes the fixture through IAsyncLifetime.DisposeAsync.
public sealed class CatalogAndCartFixture : IAsyncLifetime
#pragma warning restore CA1001
{
    private const string DefaultServer = "Data Source=(localdb)\\MSSQLLocalDB;Integrated Security=True;";

    private readonly string _catalogConnectionString = new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("CATALOG_TEST_SERVER") ?? DefaultServer)
    {
        InitialCatalog = $"CatalogService_E2E_{Guid.NewGuid():N}",
    }.ConnectionString;

    private ServiceProvider? _catalog;
    private CartOverServiceBusFactory? _cart;

    public IServiceProvider Catalog => _catalog ?? throw new InvalidOperationException("Not started.");

    public HttpClient CartClient { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(ServiceBusFactAttribute.ConnectionString))
        {
            return;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Transport"] = "AzureServiceBus",
                ["Messaging:AzureServiceBus:ConnectionString"] = ServiceBusFactAttribute.ConnectionString,
                ["Messaging:AzureServiceBus:TopicName"] = CartOverServiceBusFactory.TopicName,
                ["Messaging:AzureServiceBus:EnableConsumer"] = "false",
            })
            .Build();
        _catalog = new ServiceCollection()
            .AddLogging()
            .AddCatalogApplication()
            .AddCatalogInfrastructure(_catalogConnectionString)
            .AddCatalogIntegrationEvents(configuration)
            .BuildServiceProvider();

        using (var scope = _catalog.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
        }

        await DrainTestSubscriptionAsync();
        _cart = new CartOverServiceBusFactory();
        CartClient = _cart.CreateClient();
    }

    public async Task DisposeAsync()
    {
        CartClient?.Dispose();
        if (_cart is not null)
        {
            await _cart.DisposeAsync();
        }

        if (_catalog is not null)
        {
            using (var scope = _catalog.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.EnsureDeletedAsync();
            }

            await _catalog.DisposeAsync();
        }
    }

    /// <summary>Events left by an earlier run would otherwise land in this run's fresh carts (product ids restart at 1).</summary>
    private static async Task DrainTestSubscriptionAsync()
    {
        await using var client = new ServiceBusClient(ServiceBusFactAttribute.ConnectionString);
        await using var receiver = client.CreateReceiver(
            CartOverServiceBusFactory.TopicName,
            CartOverServiceBusFactory.SubscriptionName,
            new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete });
        while ((await receiver.ReceiveMessagesAsync(100, TimeSpan.FromSeconds(2))).Count > 0)
        {
        }
    }
}

/// <summary>A change in the catalog reaches the carts through Azure Service Bus.</summary>
public sealed class CatalogToCartOverServiceBusTests(CatalogAndCartFixture fixture) : IClassFixture<CatalogAndCartFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private async Task<T> InCatalogAsync<T>(Func<ICategoryService, IProductService, Task<T>> action)
    {
        using var scope = fixture.Catalog.CreateScope();
        return await action(
            scope.ServiceProvider.GetRequiredService<ICategoryService>(),
            scope.ServiceProvider.GetRequiredService<IProductService>());
    }

    private Task<CatalogService.Domain.Entities.Product> CreateProductAsync(string name, decimal price) =>
        InCatalogAsync(async (categories, products) =>
        {
            var category = await categories.AddAsync(new CategoryRequest($"cat-{Guid.NewGuid():N}"[..20]), Ct);
            return await products.AddAsync(new ProductRequest(name, category.Id, price, Amount: 5), Ct);
        });

    private Task<CatalogService.Domain.Entities.Product> UpdateProductAsync(CatalogService.Domain.Entities.Product product, string name, decimal price) =>
        InCatalogAsync((_, products) => products.UpdateAsync(product.Id, new ProductRequest(name, product.CategoryId, price, product.Amount), null, Ct));

    private async Task AddToCartAsync(string key, CatalogService.Domain.Entities.Product product, int quantity)
    {
        var response = await fixture.CartClient.PostAsJsonAsync(
            $"/api/v1/carts/{key}/items", new { id = product.Id, name = product.Name, price = product.Price, quantity });
        response.EnsureSuccessStatusCode();
    }

    private async Task<(string Name, decimal Price, int Quantity)> WaitForLineAsync(string key, int itemId, Func<string, decimal, bool> until)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var cart = (await fixture.CartClient.GetFromJsonAsync<JsonObject>($"/api/v1/carts/{key}"))!;
            var line = cart["items"]!.AsArray().Select(i => i!.AsObject()).Single(i => (int)i["id"]! == itemId);
            var current = ((string)line["name"]!, (decimal)line["price"]!, (int)line["quantity"]!);
            if (until(current.Item1, current.Item2) || DateTime.UtcNow > deadline)
            {
                return current;
            }

            await Task.Delay(200);
        }
    }

    [ServiceBusFact]
    public async Task ChangingNameAndPriceInTheCatalog_UpdatesTheItemInEveryCart()
    {
        var product = await CreateProductAsync("Mug", 10m);
        await AddToCartAsync("alice", product, 2);
        await AddToCartAsync("bob", product, 1);

        await UpdateProductAsync(product, "Big mug", 12.50m);

        Assert.Equal(("Big mug", 12.50m, 2), await WaitForLineAsync("alice", product.Id, (name, _) => name == "Big mug"));
        Assert.Equal(("Big mug", 12.50m, 1), await WaitForLineAsync("bob", product.Id, (name, _) => name == "Big mug"));
    }

    [ServiceBusFact]
    public async Task SeveralQuickChanges_EndWithTheCartShowingTheLastOne()
    {
        var product = await CreateProductAsync("Cup", 3m);
        await AddToCartAsync("carol", product, 4);

        for (var price = 4; price <= 8; price++)
        {
            await UpdateProductAsync(product, $"Cup {price}", price);
        }

        Assert.Equal(("Cup 8", 8m, 4), await WaitForLineAsync("carol", product.Id, (_, price) => price == 8m));
    }

    [ServiceBusFact]
    public async Task AnEventTheCartCanNeverApply_IsRetriedWithBackOff_ThenMovedToTheDeadLetterQueue()
    {
        // A price with three decimals is valid nowhere in the cart: every delivery fails.
        var poison = new ProductUpdated(int.MaxValue - Random.Shared.Next(1000), 1, "Broken", null, null, 1, 1.234m, 1);
        await fixture.CartClient.PostAsJsonAsync("/api/v1/carts/dave/items", new { id = poison.ProductId, name = "Fine", price = 1m, quantity = 1 });

        await fixture.Catalog.GetRequiredService<IEventBus>().PublishAsync(poison, Ct);

        await using var client = new ServiceBusClient(ServiceBusFactAttribute.ConnectionString);
        await using var deadLetters = client.CreateReceiver(
            CartOverServiceBusFactory.TopicName,
            CartOverServiceBusFactory.SubscriptionName,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        var deadLettered = await WaitForDeadLetterAsync(deadLetters, poison.EventId.ToString());

        Assert.NotNull(deadLettered);
        Assert.Equal("MaxDeliveryCountExceeded", deadLettered.DeadLetterReason);

        // Five failed deliveries to the cart (MaxDeliveryCount), plus this one from the dead-letter queue.
        Assert.True(deadLettered.DeliveryCount >= 5, $"Delivered {deadLettered.DeliveryCount} time(s).");
        await deadLetters.CompleteMessageAsync(deadLettered);
        Assert.Equal(("Fine", 1m, 1), await WaitForLineAsync("dave", poison.ProductId, (_, _) => true));
    }

    private static async Task<ServiceBusReceivedMessage?> WaitForDeadLetterAsync(ServiceBusReceiver deadLetters, string messageId)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var message in await deadLetters.ReceiveMessagesAsync(50, TimeSpan.FromSeconds(2)))
            {
                if (message.MessageId == messageId)
                {
                    return message;
                }

                // Left by an earlier run: let it be.
                await deadLetters.AbandonMessageAsync(message);
            }
        }

        return null;
    }
}
