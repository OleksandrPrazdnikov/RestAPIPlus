using CatalogService.Domain.Exceptions;

namespace CatalogService.Domain;

internal static class Rules
{
    public const int NameMaxLength = 50;
    public const decimal PriceMax = 9_999_999_999_999_999.99m;

    public static string Name(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ValidationFailedException("Name is required.");
        }

        var name = value.Trim();
        if (name.Length > NameMaxLength)
        {
            throw new ValidationFailedException($"Name must be at most {NameMaxLength} characters long.");
        }

        return name;
    }

    public static Uri? Image(Uri? value)
    {
        if (value is not null && (!value.IsAbsoluteUri || (value.Scheme != Uri.UriSchemeHttp && value.Scheme != Uri.UriSchemeHttps)))
        {
            throw new ValidationFailedException("Image must be an absolute http or https URL.");
        }

        return value;
    }

    public static int? ReferenceId(int? value, string field)
    {
        if (value is <= 0)
        {
            throw new ValidationFailedException($"{field} must be a positive identifier.");
        }

        return value;
    }

    public static decimal Price(decimal value)
    {
        if (value < 0 || value > PriceMax)
        {
            throw new ValidationFailedException($"Price must be between 0 and {PriceMax}.");
        }

        if (decimal.Round(value, 2) != value)
        {
            throw new ValidationFailedException("Price must have at most 2 decimal places.");
        }

        return value;
    }

    public static int Amount(int value)
    {
        if (value <= 0)
        {
            throw new ValidationFailedException("Amount must be a positive number.");
        }

        return value;
    }
}
