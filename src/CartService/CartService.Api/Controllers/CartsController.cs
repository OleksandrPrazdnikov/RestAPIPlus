using ApiCommon;
using Asp.Versioning;
using CartService.Api.Contracts;
using CartService.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CartService.Api.Controllers;

/// <summary>Shopping carts and their items. A cart is identified by a key chosen by the client.</summary>
/// <remarks>Open to both roles, Manager and StoreCustomer: 401 without a valid access token, 403 for a token without either role.</remarks>
[ApiController]
[Authorize(Policy = Policies.ShopUser)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ApiVersion("1.0")]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/carts")]
public sealed class CartsController(ICartService carts) : ControllerBase
{
    /// <summary>Gets a cart together with its items.</summary>
    /// <param name="key">Unique key of the cart.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The cart: its key and the list of its items.</returns>
    /// <response code="200">The cart.</response>
    /// <response code="404">There is no cart for the key.</response>
    [HttpGet("{key}")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType<CartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CartResponse>> GetCart(string key, CancellationToken cancellationToken)
    {
        var cart = await carts.GetAsync(key, cancellationToken);
        return cart is null ? CartNotFound(key) : Ok(CartResponse.From(cart));
    }

    /// <summary>Gets the items of a cart.</summary>
    /// <remarks>Version 2 returns the bare list of items; version 1 wraps it in a cart model with the key.</remarks>
    /// <param name="key">Unique key of the cart.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The items of the cart, an empty list when the cart is empty.</returns>
    /// <response code="200">The items of the cart.</response>
    /// <response code="404">There is no cart for the key.</response>
    [HttpGet("{key}")]
    [MapToApiVersion("2.0")]
    [ProducesResponseType<IReadOnlyList<CartItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<CartItemResponse>>> GetCartItems(string key, CancellationToken cancellationToken)
    {
        var cart = await carts.GetAsync(key, cancellationToken);
        return cart is null ? CartNotFound(key) : Ok(cart.Items.Select(CartItemResponse.From).ToList());
    }

    /// <summary>Adds an item to a cart.</summary>
    /// <remarks>
    /// The cart is created when there is none for the key. When the cart already holds an item with the same id,
    /// the quantities are summed, the name and price of the request replace the stored ones, and so does the image
    /// unless the request has none.
    /// <para>
    /// When the service is configured with a Catalog Service address, the name, price and image are taken from the catalog
    /// and the values in the request are ignored; a product the catalog does not know is rejected.
    /// </para>
    /// </remarks>
    /// <param name="key">Unique key of the cart, at most 100 characters.</param>
    /// <param name="request">The item to add.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The resulting line of the cart.</returns>
    /// <response code="200">The item was added.</response>
    /// <response code="400">The key or the item is invalid, or the catalog does not know the product.</response>
    /// <response code="503">The catalog is configured but could not be reached.</response>
    [HttpPost("{key}/items")]
    [ProducesResponseType<CartItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CartItemResponse>> AddItem(string key, AddCartItemRequest request, CancellationToken cancellationToken)
    {
        var line = await carts.AddItemAsync(
            key, new CartItemRequest(request.Id, request.Name, request.Price, request.Quantity, request.Image), cancellationToken);
        return Ok(CartItemResponse.From(line));
    }

    /// <summary>Removes an item from a cart.</summary>
    /// <remarks>The cart stays even when its last item is removed.</remarks>
    /// <param name="key">Unique key of the cart.</param>
    /// <param name="itemId">Identifier of the item to remove.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <response code="200">The item was removed.</response>
    /// <response code="404">There is no cart for the key, or the cart does not contain the item.</response>
    [HttpDelete("{key}/items/{itemId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveItem(string key, int itemId, CancellationToken cancellationToken)
    {
        await carts.RemoveItemAsync(key, itemId, cancellationToken);
        return Ok();
    }

    private ObjectResult CartNotFound(string key) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found", detail: $"Cart '{key}' was not found.");
}
