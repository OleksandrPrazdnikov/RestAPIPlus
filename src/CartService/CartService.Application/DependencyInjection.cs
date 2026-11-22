using CartService.Application.Abstractions;
using CartService.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CartService.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCartApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<ICartService, ShoppingCartService>();
        services.AddScoped<IProductChangeHandler, ProductChangeHandler>();
        return services;
    }
}
