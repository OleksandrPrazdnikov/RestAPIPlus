using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCommon;

/// <summary>The realm roles of Keycloak (realm <c>restapiplus</c>) the services authorize by.</summary>
public static class Roles
{
    /// <summary>Administrator: the only role that may change the catalog (create, update, delete).</summary>
    public const string Admin = "admin";

    /// <summary>BackOffice manager: reads the catalog, works with carts.</summary>
    public const string Manager = "Manager";

    /// <summary>Store customer: reads the catalog, works with carts.</summary>
    public const string StoreCustomer = "StoreCustomer";
}

/// <summary>Names of the authorization policies the services share.</summary>
public static class Policies
{
    /// <summary>Any user with one of the shop roles (<see cref="Roles.Admin"/>, <see cref="Roles.Manager"/> or <see cref="Roles.StoreCustomer"/>).</summary>
    public const string ShopUser = nameof(ShopUser);

    /// <summary>Only the <see cref="Roles.Admin"/> role: every endpoint that changes data in the catalog.</summary>
    public const string AdminOnly = nameof(AdminOnly);
}

/// <summary>
/// JWT bearer authentication against the Keycloak realm. Every service accepts the same access tokens:
/// the same issuer (<c>Authentication:Authority</c>) and keys, and each checks that its own name is in <c>aud</c>
/// (<c>Authentication:Audience</c>). See docs/en/10-authorization.md.
/// </summary>
public static class ServiceAuthenticationExtensions
{
    /// <summary>The claim Keycloak puts the realm roles in (protocol mapper "roles" of the client <c>shop-client</c>).</summary>
    public const string RoleClaimType = "roles";

    /// <summary>
    /// Registers JWT bearer validation and the shared policies. Every endpoint needs a valid token
    /// (the fallback policy); endpoints narrow that down with <c>[Authorize(Policy = ...)]</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration with the <c>Authentication</c> section.</param>
    public static IServiceCollection AddServiceAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection("Authentication");
        var authority = section["Authority"];
        var audience = section["Audience"];

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // The signing keys and the issuer come from {Authority}/.well-known/openid-configuration and are cached.
                options.Authority = authority;
                options.Audience = audience;
                options.RequireHttpsMetadata = section.GetValue("RequireHttpsMetadata", true);

                // Keep the claim names of the token (sub, roles, preferred_username) instead of the long WS-* URIs.
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "preferred_username";
                options.TokenValidationParameters.RoleClaimType = RoleClaimType;
                options.TokenValidationParameters.ValidateIssuer = true;
                options.TokenValidationParameters.ValidateAudience = true;
                options.TokenValidationParameters.ValidateLifetime = true;
                options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
            });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.ShopUser, policy => policy.RequireRole(Roles.Admin, Roles.Manager, Roles.StoreCustomer))
            .AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(Roles.Admin));

        return services;
    }
}
