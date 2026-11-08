using CartService.Domain.Exceptions;

namespace CartService.Application.Exceptions;

/// <summary>The cart or the cart item an operation targets does not exist.</summary>
public sealed class NotFoundException : CartException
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
}
