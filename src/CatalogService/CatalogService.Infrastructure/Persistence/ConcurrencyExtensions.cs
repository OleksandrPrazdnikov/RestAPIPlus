using CatalogService.Application.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.Infrastructure.Persistence;

internal static class ConcurrencyExtensions
{
    /// <summary>Saves; when another request changed or deleted the row after it was read, reports it as a conflict instead of a database error.</summary>
    public static async Task SaveChangesOrConflictAsync(this DbContext context, string entity, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException($"The {entity} was changed or deleted by someone else; read it again and repeat the change.", ex);
        }
    }
}
