using System.Collections.Concurrent;
using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CatalogService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RestAPIPlus.Tests;

namespace CatalogService.IntegrationTests.GraphQL;

/// <summary>Records the text of every SQL command the API sends, to count round trips and see the selected columns.</summary>
public sealed class SqlCommandRecorder : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _commands = new();
    private int _blocking;

    public IReadOnlyList<string> Commands => [.. _commands];

    /// <summary>Commands sent synchronously, blocking a thread of the server; the API should send none.</summary>
    public int BlockingCommands => Volatile.Read(ref _blocking);

    public void Clear()
    {
        _commands.Clear();
        Volatile.Write(ref _blocking, 0);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _commands.Enqueue(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        _commands.Enqueue(command.CommandText);
        Interlocked.Increment(ref _blocking);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        _commands.Enqueue(command.CommandText);
        Interlocked.Increment(ref _blocking);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        _commands.Enqueue(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>
/// The real API (REST and GraphQL) on the throw-away database of the fixture, with an admin token by default
/// and every SQL command recorded in <see cref="Sql"/>.
/// </summary>
public sealed class CatalogGraphQLFactory(string connectionString) : WebApplicationFactory<Program>
{
    public SqlCommandRecorder Sql { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Catalog", connectionString)
            .UseSetting("Messaging:Transport", "InProcess")
            .UseTestJwt()
            .ConfigureTestServices(services => services.ConfigureDbContext<CatalogDbContext>(options => options.AddInterceptors(Sql)));

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.WithRoles(TestJwt.Admin, TestJwt.Manager);
    }
}

/// <summary>Sends GraphQL operations to <c>/graphql</c> and reads the response.</summary>
internal static class GraphQLClient
{
    private static readonly Uri Endpoint = new("/graphql", UriKind.Relative);

    public static async Task<JsonObject> GraphQLAsync(this HttpClient client, string query, object? variables = null)
    {
        using var response = await client.PostAsJsonAsync(Endpoint, new { query, variables });
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        return body ?? throw new InvalidOperationException($"Empty GraphQL response ({response.StatusCode}).");
    }

    /// <summary>The data of a response that must have no errors.</summary>
    public static async Task<JsonNode> DataAsync(this HttpClient client, string query, object? variables = null)
    {
        var result = await client.GraphQLAsync(query, variables);
        Assert.True(result["errors"] is null, result.ToJsonString());
        return result["data"]!;
    }

    /// <summary>The codes of the errors of a response.</summary>
    public static IReadOnlyList<string?> ErrorCodes(this JsonObject result) =>
        result["errors"] is JsonArray errors
            ? [.. errors.Select(e => (string?)e!["extensions"]?["code"])]
            : [];
}
