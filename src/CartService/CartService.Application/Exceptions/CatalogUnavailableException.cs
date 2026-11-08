using CartService.Domain.Exceptions;

namespace CartService.Application.Exceptions;

/// <summary>The Catalog Service did not give a usable answer, so an item cannot be checked right now.</summary>
public sealed class CatalogUnavailableException : CartException
{
    public CatalogUnavailableException()
    {
    }

    public CatalogUnavailableException(string message)
        : base(message)
    {
    }

    public CatalogUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
