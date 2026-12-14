using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using CartService.Api.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests.Api;

/// <summary>Both roles may use the carts; every request's token details are logged, the token itself never.</summary>
public sealed class CartAuthorizationTests : IDisposable
{
    private readonly CartApiFactory _cart = new();
    private readonly RecordingLoggerProvider _logs = new();
    private readonly WebApplicationFactory<Program> _factory;

    public CartAuthorizationTests() =>
        _factory = _cart.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(_logs)));

    public void Dispose()
    {
        _factory.Dispose();
        _cart.Dispose();
        _logs.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private static object Mug => new { id = 1, name = "Mug", price = 9.5m, quantity = 1 };

    [Theory]
    [InlineData(TestJwt.StoreCustomer)]
    [InlineData(TestJwt.Manager)]
    public async Task EveryEndpoint_IsOpenToBothRoles(string role)
    {
        using var client = _factory.CreateClient().WithRoles(role);
        var key = $"cart-{role}";

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Url($"/api/v1/carts/{key}/items"), Mug)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v1/carts/{key}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v2/carts/{key}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(Url($"/api/v1/carts/{key}/items/1"))).StatusCode);
    }

    [Fact]
    public async Task WithoutToken_Returns401()
    {
        using var client = _factory.CreateClient().WithToken(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), Mug)).StatusCode);
    }

    [Fact]
    public async Task TokenWithoutAShopRole_Returns403()
    {
        using var client = _factory.CreateClient().WithRoles();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
    }

    [Fact]
    public async Task ForgedToken_Returns401AndIsLoggedAsRejected()
    {
        using var client = _factory.CreateClient().WithToken(TestJwt.CreateForgedToken(TestJwt.Manager));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
        Assert.Contains(_logs.Messages, m => m.Contains("no valid access token", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Middleware_LogsTheClaimsOfTheTokenButNotTheToken()
    {
        var token = TestJwt.CreateToken("customer", TestJwt.StoreCustomer);
        using var client = _factory.CreateClient().WithToken(token);

        await client.GetAsync(Url("/api/v1/carts/alice"));

        var entry = Assert.Single(_logs.Messages, m => m.StartsWith("Access token for GET /api/v1/carts/alice", StringComparison.Ordinal));
        Assert.Contains("user=customer", entry, StringComparison.Ordinal);
        Assert.Contains("client=shop-client", entry, StringComparison.Ordinal);
        Assert.Contains($"issuer={TestJwt.Issuer}", entry, StringComparison.Ordinal);
        Assert.Contains("audience=[catalog-api, cart-api]", entry, StringComparison.Ordinal);
        Assert.Contains("roles=[StoreCustomer]", entry, StringComparison.Ordinal);
        Assert.Contains("permissions=[Read]", entry, StringComparison.Ordinal);
        Assert.Contains("expires=", entry, StringComparison.Ordinal);
        Assert.DoesNotContain(_logs.Messages, m => m.Contains(token.Split('.')[2], StringComparison.Ordinal));
        Assert.DoesNotContain(_logs.Messages, m => m.Contains(token, StringComparison.Ordinal));
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages;

        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(AccessTokenLoggingMiddleware).FullName ? new Logger(_messages) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}
