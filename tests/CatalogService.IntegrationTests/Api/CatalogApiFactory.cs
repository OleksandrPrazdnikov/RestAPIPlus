using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RestAPIPlus.Tests;

namespace CatalogService.IntegrationTests.Api;

/// <summary>
/// Hosts the real API in memory on top of the throw-away SQL Server database of the fixture.
/// Its clients carry an admin token (roles admin and Manager, as Keycloak issues them) unless a test sets another one (<see cref="TestJwt"/>).
/// </summary>
public sealed class CatalogApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Catalog", connectionString)
            .UseSetting("Messaging:Transport", "InProcess")
            .UseTestJwt();

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.WithRoles(TestJwt.Admin, TestJwt.Manager);
    }
}
