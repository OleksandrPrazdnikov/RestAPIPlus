using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CartService.Domain.Entities;

namespace CartService.Api.Contracts;

/// <summary>An item to put into a cart. Value-type fields must be present in the JSON body (no silent 0).</summary>
/// <param name="Id">Identifier of the item in the catalog.</param>
/// <param name="Name">Display name, at most 50 characters.</param>
/// <param name="Price">Unit price with at most two decimal places, not negative.</param>
/// <param name="Quantity">How many units to add, a positive number.</param>
/// <param name="Image">Optional absolute http or https URL of the picture.</param>
public sealed record AddCartItemRequest(
    [property: JsonRequired][Range(1, int.MaxValue)] int Id,
    [Required, StringLength(CartItem.NameMaxLength)] string Name,
    [property: JsonRequired][Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [property: JsonRequired][Range(1, int.MaxValue)] int Quantity,
    Uri? Image = null);

/// <summary>A line of a cart.</summary>
/// <param name="Id">Identifier of the item in the catalog.</param>
/// <param name="Name">Display name.</param>
/// <param name="Price">Unit price.</param>
/// <param name="Quantity">Units of the item in the cart.</param>
/// <param name="Image">URL of the picture, if there is one.</param>
public sealed record CartItemResponse(int Id, string Name, decimal Price, int Quantity, Uri? Image)
{
    public static CartItemResponse From(CartItem item) =>
        new(item.Id, item.Name, item.Price, item.Quantity, item.Image);
}

/// <summary>A cart with its lines (API version 1).</summary>
/// <param name="Key">Unique key of the cart.</param>
/// <param name="Items">Lines of the cart, empty when everything was removed.</param>
public sealed record CartResponse(string Key, IReadOnlyList<CartItemResponse> Items)
{
    public static CartResponse From(Cart cart) =>
        new(cart.Key, [.. cart.Items.Select(CartItemResponse.From)]);
}
