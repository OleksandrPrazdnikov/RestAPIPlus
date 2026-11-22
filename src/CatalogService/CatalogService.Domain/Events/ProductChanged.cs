using CatalogService.Domain.Entities;

namespace CatalogService.Domain.Events;

/// <summary>
/// A stored product got new values. Raised only when at least one property really changed;
/// the product itself is the snapshot, read when the change is saved.
/// </summary>
public sealed record ProductChanged(Product Product) : IDomainEvent;
