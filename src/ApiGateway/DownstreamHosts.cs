namespace ApiGateway;

/// <summary>One downstream address of ocelot.json and the address to use instead, such as <c>localhost:5090</c> → <c>catalog-service:8080</c>.</summary>
public sealed class DownstreamHostRewrite
{
    public string From { get; set; } = "";

    public string To { get; set; } = "";
}

/// <summary>
/// ocelot.json names the services the way <c>dotnet run</c> starts them (localhost:5090, localhost:5100). In a container
/// they are elsewhere (catalog-service:8080, ...): the <c>DownstreamHosts</c> setting moves every route and every Swagger
/// document there, so the routes are written once. Example: <c>DownstreamHosts__0__From=localhost:5090</c>,
/// <c>DownstreamHosts__0__To=catalog-service:8080</c>.
/// </summary>
/// <remarks>
/// The new addresses are laid over the configuration itself, so Ocelot and SwaggerForOcelot (which reads the Swagger
/// end points and routes on its own) see the same values.
/// </remarks>
public static class DownstreamHosts
{
    public static ConfigurationManager ApplyDownstreamHostRewrites(this ConfigurationManager configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var rewrites = configuration.GetSection("DownstreamHosts").Get<List<DownstreamHostRewrite>>() ?? [];
        var map = rewrites.ToDictionary(r => r.From, r => new Uri($"http://{r.To}"), StringComparer.OrdinalIgnoreCase);
        if (map.Count == 0)
        {
            return configuration;
        }

        var overrides = new Dictionary<string, string?>();

        foreach (var route in configuration.GetSection("Routes").GetChildren())
        {
            foreach (var hostAndPort in route.GetSection("DownstreamHostAndPorts").GetChildren())
            {
                if (map.TryGetValue($"{hostAndPort["Host"]}:{hostAndPort["Port"]}", out var to))
                {
                    overrides[$"{hostAndPort.Path}:Host"] = to.Host;
                    overrides[$"{hostAndPort.Path}:Port"] = to.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }

        foreach (var endPoint in configuration.GetSection("SwaggerEndPoints").GetChildren())
        {
            foreach (var document in endPoint.GetSection("Config").GetChildren())
            {
                if (document["Url"] is { } url
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && map.TryGetValue($"{uri.Host}:{uri.Port}", out var to))
                {
                    overrides[$"{document.Path}:Url"] = new UriBuilder(uri) { Host = to.Host, Port = to.Port }.Uri.ToString();
                }
            }
        }

        configuration.AddInMemoryCollection(overrides);
        return configuration;
    }
}
