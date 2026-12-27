using System.Collections.Concurrent;
using CartService.Grpc.V1;
using CartService.IntegrationTests.Api;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests.Grpc;

/// <summary>
/// The real Cart API in memory (<see cref="CartApiFactory"/>) with a gRPC channel over the test server, and the log records
/// of the gRPC service and its interceptor.
/// </summary>
public sealed class CartGrpcFixture : IDisposable
{
    private readonly CartApiFactory _cart = new();
    private readonly WebApplicationFactory<Program> _factory;

    public CartGrpcFixture()
    {
        _factory = _cart.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(Logs)));
        Channel = GrpcChannel.ForAddress(_factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = _factory.Server.CreateHandler() });
        Client = new Carts.CartsClient(Channel);
    }

    public GrpcChannel Channel { get; }

    public Carts.CartsClient Client { get; }

    public RecordingLoggerProvider Logs { get; } = new();

    /// <summary>A REST client of the same API, to check that both APIs see the same carts.</summary>
    public HttpClient CreateHttpClient() => _factory.CreateClient().WithRoles(TestJwt.StoreCustomer);

    /// <summary>Call headers with a bearer token of a user with the given roles (StoreCustomer by default).</summary>
    public static Metadata As(params string[] roles)
    {
        roles = roles.Length == 0 ? [TestJwt.StoreCustomer] : roles;
        return WithToken(TestJwt.CreateToken(roles[0].ToLowerInvariant(), roles));
    }

    public static Metadata WithToken(string? token) =>
        token is null ? [] : new Metadata { { "authorization", $"Bearer {token}" } };

    public static CartItem Item(int id, int quantity = 1, decimal price = 9.5m, string? name = null, string image = "") => new()
    {
        Id = id,
        Name = name ?? $"Item {id}",
        Price = Price(price),
        Quantity = quantity,
        Image = image,
    };

    /// <summary>The wire form of a price: whole units and billionths, both with the sign of the value.</summary>
    public static DecimalValue Price(decimal value)
    {
        var units = decimal.Truncate(value);
        return new DecimalValue { Units = (long)units, Nanos = (int)((value - units) * 1_000_000_000m) };
    }

    public static decimal ToDecimal(DecimalValue value) => value.Units + (value.Nanos / 1_000_000_000m);

    public static AddItemRequest Add(string cartKey, CartItem item) => new() { CartKey = cartKey, Item = item };

    public void Dispose()
    {
        Channel.Dispose();
        _factory.Dispose();
        _cart.Dispose();
        Logs.Dispose();
    }

    public sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages;

        /// <summary>Waits until a message containing <paramref name="text"/> is logged; the server may finish after the client.</summary>
        public async Task<bool> WaitForAsync(string text)
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                if (_messages.Any(m => m.Contains(text, StringComparison.Ordinal)))
                {
                    return true;
                }

                await Task.Delay(100);
            }

            return false;
        }

        public ILogger CreateLogger(string categoryName) =>
            categoryName.StartsWith("CartService.Api.Grpc.", StringComparison.Ordinal)
                ? new Logger(_messages)
                : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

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
