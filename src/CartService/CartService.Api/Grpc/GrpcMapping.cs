using CartService.Application.Abstractions;
using CartService.Domain.Exceptions;
using CartService.Grpc.V1;
using DomainCart = CartService.Domain.Entities.Cart;
using DomainCartItem = CartService.Domain.Entities.CartItem;
using GrpcCartItem = CartService.Grpc.V1.CartItem;

namespace CartService.Api.Grpc;

/// <summary>Converts between the messages of <c>cart.proto</c> and the cart model of the application.</summary>
internal static class GrpcMapping
{
    private const decimal NanosPerUnit = 1_000_000_000m;
    private const int MaxNanos = 999_999_999;

    public static CartReply ToReply(this DomainCart cart)
    {
        var reply = new CartReply { CartKey = cart.Key };
        reply.Items.AddRange(cart.Items.Select(ToMessage));
        return reply;
    }

    public static GrpcCartItem ToMessage(this DomainCartItem item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Price = ToDecimalValue(item.Price),
        Quantity = item.Quantity,
        Image = item.Image?.AbsoluteUri ?? string.Empty,
    };

    /// <summary>The request of the application; the domain checks the values, malformed fields of the message are rejected here.</summary>
    /// <exception cref="ValidationFailedException">The item, its price or its image is missing or malformed.</exception>
    public static CartItemRequest ToCartItemRequest(this GrpcCartItem? item)
    {
        if (item is null)
        {
            throw new ValidationFailedException("Item is required.");
        }

        Uri? image = null;
        if (!string.IsNullOrWhiteSpace(item.Image) && !Uri.TryCreate(item.Image, UriKind.Absolute, out image))
        {
            throw new ValidationFailedException("Image must be an absolute http or https URL.");
        }

        var price = item.Price ?? throw new ValidationFailedException("Price is required.");
        return new CartItemRequest(item.Id, item.Name, ToDecimal(price), item.Quantity, image);
    }

    public static DecimalValue ToDecimalValue(decimal value)
    {
        var units = decimal.Truncate(value);
        return new DecimalValue { Units = (long)units, Nanos = (int)((value - units) * NanosPerUnit) };
    }

    /// <exception cref="ValidationFailedException">nanos is out of range or its sign differs from the sign of units.</exception>
    public static decimal ToDecimal(DecimalValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Nanos is < -MaxNanos or > MaxNanos || (value.Units > 0 && value.Nanos < 0) || (value.Units < 0 && value.Nanos > 0))
        {
            throw new ValidationFailedException("Price is malformed: nanos must be within ±999999999 and have the sign of units.");
        }

        return value.Units + (value.Nanos / NanosPerUnit);
    }
}
