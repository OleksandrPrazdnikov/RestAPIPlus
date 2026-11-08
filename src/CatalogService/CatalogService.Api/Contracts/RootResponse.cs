using CatalogService.Api.Hypermedia;

namespace CatalogService.Api.Contracts;

/// <summary>Entry point of an API version: a client needs to know only this URL and then follows the links.</summary>
public sealed record RootResponse(string Name, string Version, IReadOnlyList<Link> Links);
