using System.Globalization;
using System.Security.Claims;
using Microsoft.Net.Http.Headers;

namespace CartService.Api.Middleware;

/// <summary>
/// Logs the details of the identity behind the access token of every request: who (sub, preferred_username),
/// through which client (azp), issued by whom and for whom (iss, aud), with which roles, permissions and scopes,
/// and how long the token is valid. Runs after authentication, so it only reports claims of a token whose
/// signature, issuer, audience and lifetime have been checked. The token itself is never logged: whoever reads
/// the log must not be able to replay it.
/// </summary>
public sealed partial class AccessTokenLoggingMiddleware(RequestDelegate next, ILogger<AccessTokenLoggingMiddleware> logger)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var user = context.User;
        var method = context.Request.Method;
        string path = context.Request.Path;
        if (user.Identity is { IsAuthenticated: true })
        {
            LogToken(method, path, user);
        }
        else if (context.Request.Headers.ContainsKey(HeaderNames.Authorization))
        {
            LogRejected(logger, method, path);
        }
        else
        {
            LogAnonymous(logger, method, path);
        }

        return next(context);
    }

    private void LogToken(string method, string path, ClaimsPrincipal user)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var issuedAt = UnixTime(user.FindFirst("iat")?.Value);
        var expiresAt = UnixTime(user.FindFirst("exp")?.Value);
        var expiresIn = expiresAt is { } expires ? Math.Max(0, (int)(expires - DateTimeOffset.UtcNow).TotalSeconds) : -1;
        var details = new TokenDetails(
            Value(user, "sub"),
            Value(user, "preferred_username"),
            Value(user, "email"),
            Value(user, "azp"),
            Value(user, "iss"),
            Values(user, "aud"),
            Values(user, "roles"),
            Values(user, "permissions"),
            Value(user, "scope"),
            Value(user, "sid"),
            Value(user, "jti"),
            issuedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "-",
            expiresAt?.ToString("O", CultureInfo.InvariantCulture) ?? "-");

        LogAccessToken(
            logger, method, path, details.Subject, details.UserName, details.Email, details.Client, details.Issuer,
            details.Audience, details.Roles, details.Permissions, details.Scope, details.SessionId, details.TokenId,
            details.IssuedAt, details.ExpiresAt, expiresIn);
    }

    private sealed record TokenDetails(
        string Subject, string UserName, string Email, string Client, string Issuer, string Audience, string Roles,
        string Permissions, string Scope, string SessionId, string TokenId, string IssuedAt, string ExpiresAt);

    private static string Value(ClaimsPrincipal user, string type) => user.FindFirst(type)?.Value ?? "-";

    private static string Values(ClaimsPrincipal user, string type)
    {
        var values = user.FindAll(type).Select(c => c.Value).ToArray();
        return values.Length == 0 ? "-" : string.Join(", ", values);
    }

    private static DateTimeOffset? UnixTime(string? seconds) =>
        long.TryParse(seconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? DateTimeOffset.FromUnixTimeSeconds(value)
            : null;

    [LoggerMessage(EventId = 1, Level = LogLevel.Information,
        Message = "Access token for {Method} {Path}: sub={Subject}, user={UserName}, email={Email}, client={Client}, " +
                  "issuer={Issuer}, audience=[{Audience}], roles=[{Roles}], permissions=[{Permissions}], scope={Scope}, " +
                  "session={SessionId}, token id={TokenId}, issued={IssuedAt}, expires={ExpiresAt} (in {ExpiresInSeconds} s)")]
    private static partial void LogAccessToken(
        ILogger logger, string method, string path, string subject, string userName, string email, string client,
        string issuer, string audience, string roles, string permissions, string scope, string sessionId, string tokenId,
        string issuedAt, string expiresAt, int expiresInSeconds);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning,
        Message = "{Method} {Path}: the Authorization header holds no valid access token (bad signature, issuer, audience or expired)")]
    private static partial void LogRejected(ILogger logger, string method, string path);

    [LoggerMessage(EventId = 3, Level = LogLevel.Debug, Message = "{Method} {Path}: no access token")]
    private static partial void LogAnonymous(ILogger logger, string method, string path);
}
