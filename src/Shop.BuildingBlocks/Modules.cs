using System.Security.Claims;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Shop.BuildingBlocks;

/// <summary>
/// A bounded context (Catalog, Ordering, Warehouse, Reporting). Each module owns its data
/// and exposes only HTTP endpoints, integration events and contracts from Shop.Contracts.
/// </summary>
public interface IModule
{
    void Register(IServiceCollection services);

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

/// <summary>Roles issued by the central identity provider; also used as authorization policy names.</summary>
public static class Roles
{
    public const string Customer = "customer";
    public const string Courier = "courier";
    public const string BackOffice = "backoffice";
    public const string Warehouse = "warehouse";
    public const string Reporting = "reporting";

    public static IReadOnlyList<string> All { get; } = [Customer, Courier, BackOffice, Warehouse, Reporting];
}

public static class BuildingBlocksExtensions
{
    public static IServiceCollection AddBuildingBlocks(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddInProcessEventBus();
        services.AddProblemDetails();
        services.AddExceptionHandler<DomainExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Registers the in-process bus as <see cref="IEventBus"/> unless a transport is already registered.
    /// A service that only publishes and has no broker configured uses it as a harmless default.
    /// </summary>
    public static IServiceCollection AddInProcessEventBus(this IServiceCollection services)
    {
        services.TryAddScoped<IEventBus, InProcessEventBus>();
        return services;
    }

    /// <summary>Stable user id from the identity provider ("sub" claim).</summary>
    public static string GetUserId(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue("sub")
            ?? throw new InvalidOperationException("Authenticated user has no subject claim.");
    }
}
