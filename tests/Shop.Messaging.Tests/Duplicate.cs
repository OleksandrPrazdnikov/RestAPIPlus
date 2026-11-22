using Shop.BuildingBlocks;

namespace Shop.Messaging.Tests.Duplicate;

/// <summary>Same name as Shop.Contracts.OrderPlaced: the registry must refuse the ambiguity.</summary>
internal sealed record OrderPlaced(Guid OrderId) : IntegrationEvent;
