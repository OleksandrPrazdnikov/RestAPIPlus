namespace CatalogService.Domain.Exceptions;

/// <summary>Base type of every error the catalog raises on purpose, so a host can map them in one place.</summary>
public abstract class CatalogException : Exception
{
    protected CatalogException()
    {
    }

    protected CatalogException(string message)
        : base(message)
    {
    }

    protected CatalogException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
