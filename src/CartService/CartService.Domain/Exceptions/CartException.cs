namespace CartService.Domain.Exceptions;

/// <summary>Base type of every error the cart raises on purpose, so a host can map them in one place.</summary>
public abstract class CartException : Exception
{
    protected CartException()
    {
    }

    protected CartException(string message)
        : base(message)
    {
    }

    protected CartException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
