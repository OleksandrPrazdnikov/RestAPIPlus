using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Exceptions;

/// <summary>The operation is valid on its own but contradicts the current state of the catalog.</summary>
public sealed class ConflictException : CatalogException
{
    public ConflictException()
    {
    }

    public ConflictException(string message)
        : base(message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
