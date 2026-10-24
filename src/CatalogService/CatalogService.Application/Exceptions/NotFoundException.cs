using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Exceptions;

/// <summary>The entity an operation targets does not exist.</summary>
public sealed class NotFoundException : CatalogException
{
    public NotFoundException()
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public static NotFoundException For(string entity, int id) => new($"{entity} {id} was not found.");
}
