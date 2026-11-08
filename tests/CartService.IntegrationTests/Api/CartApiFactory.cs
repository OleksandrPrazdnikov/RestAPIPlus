using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CartService.IntegrationTests.Api;

/// <summary>Hosts the real API in memory on top of a throw-away LiteDB file.</summary>
public sealed class CartApiFactory : WebApplicationFactory<Program>
{
    private readonly TempDatabase _database = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Cart", _database.ConnectionString);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _database.Dispose();
        GC.SuppressFinalize(this);
    }
}
