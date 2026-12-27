using System.Text.Json.Serialization;
using Asp.Versioning;
using Asp.Versioning.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Scalar.AspNetCore;

namespace ApiCommon;

/// <summary>The setup every service API shares: controllers, URL-segment versioning, problem details and one OpenAPI document per version.</summary>
public static class ServiceApiExtensions
{
    /// <summary>
    /// Registers controllers, versioning and problem details. Returns the versioning builder; the caller finishes with
    /// <c>.AddOpenApi(options =&gt; options.ConfigureServiceDocument(...))</c>. That call has to stay in the project of the API:
    /// the generator that turns XML documentation comments into OpenAPI descriptions only sees call sites in the project it compiles.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="mapException">The HTTP meaning of the exceptions the service raises on purpose, or <see langword="null"/> for the others.</param>
    public static IApiVersioningBuilder AddServiceApi(this IServiceCollection services, Func<Exception, ExceptionMapping?> mapException)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(mapException);

        services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

        services.AddHealthChecks();
        services.AddProblemDetails();
        services.AddSingleton<IExceptionHandler>(sp => new MappedExceptionHandler(sp.GetRequiredService<IProblemDetailsService>(), mapException));

        // The version is part of the URL (/api/v1/...). Every version gets an OpenAPI document of its own.
        return services
            .AddApiVersioning(options =>
            {
                options.DefaultApiVersion = new ApiVersion(1, 0);
                options.AssumeDefaultVersionWhenUnspecified = false;
                options.ReportApiVersions = true;
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddMvc()
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'V";
                options.SubstituteApiVersionInUrl = true;
            });
    }

    /// <summary>Gives one version's document its title and description and applies the shared document and schema fixes.</summary>
    /// <param name="options">The options of the document of one version.</param>
    /// <param name="title">Title of every OpenAPI document.</param>
    /// <param name="describeVersion">Description of one API version, by its major number.</param>
    public static void ConfigureServiceDocument(this VersionedOpenApiOptions options, string title, Func<int, string> describeVersion)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(describeVersion);

        options.Document.AddDocumentTransformer((document, _, _) =>
        {
            document.Info ??= new();
            document.Info.Title = title;
            document.Info.Description = describeVersion(options.Description.ApiVersion.MajorVersion ?? 1);
            return Task.CompletedTask;
        });
        options.Document.AddDocumentTransformer<ResponseMediaTypesTransformer>();
        options.Document.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
        options.Document.AddSchemaTransformer<ConstructorParameterAnnotationsTransformer>();
    }

    /// <summary>
    /// Maps the controllers, the OpenAPI document of every version (<c>/openapi/v1.json</c>, ...), the <c>/scalar</c> page
    /// and <c>/health</c>, which answers 200 while the process serves requests (it does not check the dependencies).
    /// Authentication runs before <paramref name="afterAuthentication"/>, authorization after it; the documents, the
    /// <c>/scalar</c> page and <c>/health</c> are open to anyone, the controllers need a token (see <see cref="ServiceAuthenticationExtensions"/>).
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="afterAuthentication">Middleware that needs the authenticated user, such as logging of the token.</param>
    /// <param name="afterAuthorization">
    /// Middleware that may answer instead of the endpoint but only for an allowed caller, such as the output cache.
    /// </param>
    public static WebApplication UseServiceApi(
        this WebApplication app,
        Action<IApplicationBuilder>? afterAuthentication = null,
        Action<IApplicationBuilder>? afterAuthorization = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        afterAuthentication?.Invoke(app);
        app.UseAuthorization();
        afterAuthorization?.Invoke(app);

        var documents = app.Services.GetRequiredService<Asp.Versioning.ApiExplorer.IApiVersionDescriptionProvider>()
            .ApiVersionDescriptions.Select(d => d.GroupName).ToArray();
        app.MapOpenApi().WithDocumentPerVersion().AllowAnonymous();
        app.MapScalarApiReference(options => options.AddDocuments(documents)).AllowAnonymous();
        app.MapHealthChecks("/health").AllowAnonymous();
        app.MapControllers();
        return app;
    }
}
