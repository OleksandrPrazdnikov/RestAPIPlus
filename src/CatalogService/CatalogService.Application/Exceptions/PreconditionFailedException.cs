using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Exceptions;

/// <summary>The caller worked on an outdated version of the entity, so its change is refused instead of overwriting a newer one.</summary>
public sealed class PreconditionFailedException : CatalogException
{
    public PreconditionFailedException()
    {
    }

    public PreconditionFailedException(string message)
        : base(message)
    {
    }

    public PreconditionFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public static PreconditionFailedException For(string entity, int id) =>
        new($"{entity} {id} was changed since it was read; read it again and repeat the change.");
}
