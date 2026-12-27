using CatalogService.Application.Abstractions;
using CatalogService.Infrastructure.Persistence;

namespace CatalogService.Api.GraphQL;

/// <summary>The GraphQL API of the catalog at <c>/graphql</c>, next to the REST API. See README, "GraphQL API".</summary>
internal static class CatalogGraphQLExtensions
{
    /// <summary>How deep a query may nest fields (introspection excluded): <c>products { items { category { name } } }</c> is 4.</summary>
    public const int MaxExecutionDepth = 6;

    public static IServiceCollection AddCatalogGraphQL(this IServiceCollection services, IHostEnvironment environment)
    {
        // AddAuthorization: the [Authorize] of the schema uses the ASP.NET Core policies and the JWT user of the REST API.
        // RegisterDbContextFactory: each resolver that asks for a CatalogDbContext gets a context of its own from the
        // factory, so root fields that run in parallel never share one.
        // Limits against expensive queries: the page size, the nesting depth; the cost analysis of Hot Chocolate is on by default.
        services.AddGraphQLServer()
            .AddAuthorization()
            .AddQueryType<CatalogQuery>()
            .AddMutationType<CatalogMutation>()
            .AddType<CategoryType>()
            .AddType<ProductType>()
            .AddDataLoader<CategoryByIdDataLoader>()
            .AddProjections()
            .RegisterDbContextFactory<CatalogDbContext>()
            .AddErrorFilter<CatalogErrorFilter>()
            .ModifyPagingOptions(options =>
            {
                options.DefaultPageSize = Paging.DefaultPageSize;
                options.MaxPageSize = Paging.MaxPageSize;
                options.IncludeTotalCount = true;
            })
            .AddMaxExecutionDepthRule(MaxExecutionDepth, skipIntrospectionFields: true)
            .ModifyRequestOptions(options => options.IncludeExceptionDetails = environment.IsDevelopment());
        return services;
    }

    /// <summary>
    /// Maps <c>/graphql</c>. The endpoint itself lets anonymous requests in, so that they get a GraphQL error
    /// (AUTH_NOT_AUTHENTICATED) instead of a bare 401; every field of the schema requires a token on its own.
    /// </summary>
    public static WebApplication MapCatalogGraphQL(this WebApplication app)
    {
        app.MapGraphQL()
            .WithOptions(options => options.Tool.Enable = app.Environment.IsDevelopment())
            .AllowAnonymous();
        return app;
    }
}
