using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests.Api;

/// <summary>
/// Hosts the real API in memory on top of a throw-away MongoDB database.
/// Its clients carry a StoreCustomer token unless a test sets another one (<see cref="TestJwt"/>).
/// </summary>
public sealed class CartApiFactory : WebApplicationFactory<Program>
{
    private readonly TempDatabase _database = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Cart", _database.ConnectionString)
            .UseSetting("Messaging:Transport", "InProcess")
            .UseTestJwt();

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.WithRoles(TestJwt.StoreCustomer);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _database.Dispose();
        GC.SuppressFinalize(this);
    }
}
