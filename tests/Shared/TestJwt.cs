using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace RestAPIPlus.Tests;

/// <summary>
/// Access tokens shaped like the ones of the Keycloak realm (iss, aud catalog-api and cart-api, roles, permissions),
/// signed with a test key instead of the realm key. The API keeps its real JwtBearer validation: only the key and
/// the issuer are swapped, so the tests also cover the claim mapping and the policies.
/// </summary>
internal static class TestJwt
{
    public const string Issuer = "https://keycloak.test/realms/restapiplus";
    public const string Admin = "admin";
    public const string Manager = "Manager";
    public const string StoreCustomer = "StoreCustomer";

    private static readonly SymmetricSecurityKey Key = new(Encoding.UTF8.GetBytes("restapiplus-tests-signing-key-0123456789abcdef"));

    /// <summary>Makes the API trust the test tokens instead of downloading the realm keys.</summary>
    public static IWebHostBuilder UseTestJwt(this IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.MetadataAddress = null!;
                options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                options.TokenValidationParameters.ValidIssuer = Issuer;
                options.TokenValidationParameters.IssuerSigningKey = Key;
            }));

    /// <summary>A token for a user with the given realm roles.</summary>
    public static string CreateToken(string userName, params string[] roles) =>
        CreateToken(userName, roles, Key, Issuer, ["catalog-api", "cart-api"]);

    /// <summary>A token signed with another key: a forged token the API must reject.</summary>
    public static string CreateForgedToken(params string[] roles) =>
        CreateToken("mallory", roles, new SymmetricSecurityKey(Encoding.UTF8.GetBytes("a-key-that-is-not-the-realm-key-0123456789")), Issuer, ["catalog-api", "cart-api"]);

    /// <summary>A token issued for some other API only.</summary>
    public static string CreateTokenForAudience(string audience, params string[] roles) =>
        CreateToken("someone", roles, Key, Issuer, [audience]);

    public static HttpClient WithToken(this HttpClient client, string? token)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static HttpClient WithRoles(this HttpClient client, params string[] roles) =>
        client.WithToken(CreateToken(roles.Length == 0 ? "nobody" : roles[0].ToLowerInvariant(), roles));

    private static string CreateToken(string userName, string[] roles, SecurityKey key, string issuer, string[] audiences)
    {
        var permissions = roles.Contains(Manager) || roles.Contains(Admin) ? new[] { "Read", "Create", "Update", "Delete" } : roles.Length > 0 ? ["Read"] : [];
        var claims = new Dictionary<string, object>
        {
            ["sub"] = Guid.NewGuid().ToString(),
            ["preferred_username"] = userName,
            ["azp"] = "shop-client",
            ["aud"] = audiences,
            ["roles"] = roles,
            ["permissions"] = permissions,
        };
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Claims = claims,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
    }
}
