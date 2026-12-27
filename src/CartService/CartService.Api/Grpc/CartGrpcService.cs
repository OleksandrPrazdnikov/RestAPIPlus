using ApiCommon;
using CartService.Application.Abstractions;
using CartService.Application.Exceptions;
using CartService.Domain.Exceptions;
using CartService.Grpc.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using DomainCart = CartService.Domain.Entities.Cart;

namespace CartService.Api.Grpc;

/// <summary>
/// The gRPC API of the carts (<c>Protos/cart.proto</c> in CartService.Grpc.Contracts). A thin adapter over
/// <see cref="ICartService"/>, the same service the REST controller uses, so the rules, the catalog check and the storage are shared.
/// </summary>
/// <remarks>
/// Open to the same roles as the REST API (policy <see cref="Policies.ShopUser"/>): without a valid token the call ends with
/// UNAUTHENTICATED, with a token without a shop role with PERMISSION_DENIED. Errors become status codes in
/// <see cref="GrpcExceptionInterceptor"/>. The cancellation token of the call reaches every read, write and storage call,
/// so a cancelled call or a disconnected client stops the work.
/// </remarks>
[Authorize(Policy = Policies.ShopUser)]
public sealed partial class CartGrpcService(ICartService carts, ILogger<CartGrpcService> logger) : Carts.CartsBase
{
    /// <inheritdoc/>
    public override async Task<CartReply> GetCartItems(GetCartRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        LogStart(nameof(GetCartItems), context, request.CartKey);

        var cart = await GetExistingCartAsync(request.CartKey, context.CancellationToken);

        LogCompleted(logger, nameof(GetCartItems), cart.Key, cart.Items.Count);
        return cart.ToReply();
    }

    /// <inheritdoc/>
    public override async Task StreamCartItems(GetCartRequest request, IServerStreamWriter<CartItem> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        LogStart(nameof(StreamCartItems), context, request.CartKey);

        var cart = await GetExistingCartAsync(request.CartKey, context.CancellationToken);
        var sent = 0;
        foreach (var item in cart.Items)
        {
            await responseStream.WriteAsync(item.ToMessage(), context.CancellationToken);
            sent++;
            LogItemStreamed(logger, cart.Key, item.Id, sent, cart.Items.Count);
        }

        LogCompleted(logger, nameof(StreamCartItems), cart.Key, sent);
    }

    /// <inheritdoc/>
    public override async Task<CartReply> AddItemsClientStream(IAsyncStreamReader<AddItemRequest> requestStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(context);
        LogStart(nameof(AddItemsClientStream), context, "(from the stream)");

        string? cartKey = null;
        var received = 0;
        await foreach (var request in requestStream.ReadAllAsync(context.CancellationToken))
        {
            received++;
            var key = string.IsNullOrEmpty(request.CartKey) ? cartKey : request.CartKey;
            if (cartKey is not null && !string.Equals(key, cartKey, StringComparison.Ordinal))
            {
                throw new ValidationFailedException(
                    $"Every message of the stream must name cart '{cartKey}', message {received} names '{request.CartKey}'.");
            }

            cartKey = key ?? throw new ValidationFailedException("The first message of the stream must name the cart (cart_key).");
            LogRequestReceived(logger, nameof(AddItemsClientStream), received, cartKey, request.Item?.Id ?? 0);
            await AddItemAsync(cartKey, request, context.CancellationToken);
        }

        if (cartKey is null)
        {
            throw new ValidationFailedException("The stream contained no items.");
        }

        var cart = await GetExistingCartAsync(cartKey, context.CancellationToken);
        LogCompleted(logger, nameof(AddItemsClientStream), cart.Key, cart.Items.Count);
        return cart.ToReply();
    }

    /// <inheritdoc/>
    public override async Task AddItemsBidiStream(
        IAsyncStreamReader<AddItemRequest> requestStream, IServerStreamWriter<CartReply> responseStream, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(requestStream);
        ArgumentNullException.ThrowIfNull(responseStream);
        ArgumentNullException.ThrowIfNull(context);
        LogStart(nameof(AddItemsBidiStream), context, "(from the stream)");

        var received = 0;
        await foreach (var request in requestStream.ReadAllAsync(context.CancellationToken))
        {
            received++;
            LogRequestReceived(logger, nameof(AddItemsBidiStream), received, request.CartKey, request.Item?.Id ?? 0);
            await AddItemAsync(request.CartKey, request, context.CancellationToken);

            var cart = await GetExistingCartAsync(request.CartKey, context.CancellationToken);
            await responseStream.WriteAsync(cart.ToReply(), context.CancellationToken);
            LogCartSent(logger, cart.Key, cart.Items.Count);
        }

        LogBidiCompleted(logger, received);
    }

    /// <inheritdoc/>
    public override async Task<CartReply> RemoveItem(RemoveItemRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        LogStart(nameof(RemoveItem), context, request.CartKey);

        await carts.RemoveItemAsync(request.CartKey, request.ItemId, context.CancellationToken);
        LogItemRemoved(logger, request.CartKey, request.ItemId);

        var cart = await GetExistingCartAsync(request.CartKey, context.CancellationToken);
        LogCompleted(logger, nameof(RemoveItem), cart.Key, cart.Items.Count);
        return cart.ToReply();
    }

    private async Task AddItemAsync(string cartKey, AddItemRequest request, CancellationToken cancellationToken)
    {
        var line = await carts.AddItemAsync(cartKey, request.Item.ToCartItemRequest(), cancellationToken);
        LogItemAdded(logger, cartKey, line.Id, line.Quantity);
    }

    private async Task<DomainCart> GetExistingCartAsync(string cartKey, CancellationToken cancellationToken) =>
        await carts.GetAsync(cartKey, cancellationToken) ?? throw new NotFoundException($"Cart '{cartKey}' was not found.");

    private void LogStart(string method, ServerCallContext context, string cartKey)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            LogStarted(logger, method, context.GetHttpContext().User.Identity?.Name ?? "(anonymous)", cartKey);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "gRPC {Method} started by {User} for cart {CartKey}")]
    private static partial void LogStarted(ILogger logger, string method, string user, string cartKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "gRPC {Method} received message {Number}: item {ItemId} for cart {CartKey}")]
    private static partial void LogRequestReceived(ILogger logger, string method, int number, string cartKey, int itemId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart {CartKey}: item {ItemId} added, the line now has {Quantity} unit(s)")]
    private static partial void LogItemAdded(ILogger logger, string cartKey, int itemId, int quantity);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart {CartKey}: item {ItemId} removed")]
    private static partial void LogItemRemoved(ILogger logger, string cartKey, int itemId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart {CartKey}: streamed item {ItemId} ({Sent} of {Total})")]
    private static partial void LogItemStreamed(ILogger logger, string cartKey, int itemId, int sent, int total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart {CartKey}: sent the updated cart with {ItemCount} item(s)")]
    private static partial void LogCartSent(ILogger logger, string cartKey, int itemCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "gRPC AddItemsBidiStream completed: {Count} item(s) added, the client closed its stream")]
    private static partial void LogBidiCompleted(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "gRPC {Method} completed for cart {CartKey}: {Count} item(s)")]
    private static partial void LogCompleted(ILogger logger, string method, string cartKey, int count);
}
