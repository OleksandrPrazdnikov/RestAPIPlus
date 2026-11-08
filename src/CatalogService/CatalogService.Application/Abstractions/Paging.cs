using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Abstractions;

public static class Paging
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    internal static void Validate(int page, int pageSize)
    {
        if (page < 1)
        {
            throw new ValidationFailedException("Page must be 1 or greater.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            throw new ValidationFailedException($"Page size must be between 1 and {MaxPageSize}.");
        }
    }
}
