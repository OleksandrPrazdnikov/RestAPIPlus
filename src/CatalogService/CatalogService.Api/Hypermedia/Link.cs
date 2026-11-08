namespace CatalogService.Api.Hypermedia;

/// <summary>A hypermedia control: what can be done next (<paramref name="Rel"/>), where (<paramref name="Href"/>) and with which verb.</summary>
public sealed record Link(string Rel, string Href, string Method = "GET");
