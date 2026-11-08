using CartService.Domain.Exceptions;

namespace CartService.Domain;

internal static class Rules
{
    public const int KeyMaxLength = 100;
    public const int NameMaxLength = 50;
    public const decimal PriceMax = 9_999_999_999_999_999.99m;

    /// <summary>The key identifies the cart, so it is validated but never trimmed or otherwise altered.</summary>
    public static string Key(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ValidationFailedException("Cart key is required.");
        }

        if (value.Length > KeyMaxLength)
        {
            throw new ValidationFailedException($"Cart key must be at most {KeyMaxLength} characters long.");
        }

        return value;
    }

    public static int ItemId(int value)
    {
        if (value <= 0)
        {
            throw new ValidationFailedException("Item id must be a positive identifier.");
        }

        return value;
    }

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

    public static int Quantity(long value)
    {
        if (value <= 0)
        {
            throw new ValidationFailedException("Quantity must be a positive number.");
        }

        if (value > int.MaxValue)
        {
            throw new ValidationFailedException("Quantity is too large.");
        }

        return (int)value;
    }
}
