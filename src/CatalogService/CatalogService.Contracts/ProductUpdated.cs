using Shop.BuildingBlocks;

namespace CatalogService.Contracts;

/// <summary>
/// Published by the Catalog Service after a product was changed (name, price, image, ...).
/// Carries the whole product as it is after the change, so a consumer never has to call the catalog back.
/// </summary>
/// <param name="ProductId">Id of the product in the catalog; the cart uses it as the item id.</param>
/// <param name="Version">
/// Version of the product after the change. It grows with every update, so a consumer can drop a duplicate
/// or an event that arrives after a newer one (at-least-once delivery, redeliveries after a failure).
/// </param>
/// <param name="Name">Current name.</param>
/// <param name="Description">Current description, may be <see langword="null"/>.</param>
/// <param name="Image">Current image URL, may be <see langword="null"/>.</param>
/// <param name="CategoryId">Current category.</param>
/// <param name="Price">Current price.</param>
/// <param name="Amount">Amount in stock.</param>
public sealed record ProductUpdated(
    int ProductId,
    int Version,
    string Name,
    string? Description,
    Uri? Image,
    int CategoryId,
    decimal Price,
    int Amount) : IntegrationEvent;
