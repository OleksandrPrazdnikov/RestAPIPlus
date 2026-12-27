# Image of the Catalog Service. The build context is the repository root, because the service shares projects and
# build settings with the others:
#   docker build -f src/CatalogService/CatalogService.Api/Dockerfile -t restapiplus/catalog-service .
# docker-compose.yml does the same, see docs/en/12-containerized-services.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# The project files first: the restored packages stay in the layer cache until a reference changes.
COPY .editorconfig Directory.Build.props Directory.Packages.props ./
COPY src/ApiCommon/ApiCommon.csproj src/ApiCommon/
COPY src/Shop.Observability/Shop.Observability.csproj src/Shop.Observability/
COPY src/Shop.BuildingBlocks/Shop.BuildingBlocks.csproj src/Shop.BuildingBlocks/
COPY src/Shop.Messaging.AzureServiceBus/Shop.Messaging.AzureServiceBus.csproj src/Shop.Messaging.AzureServiceBus/
COPY src/CatalogService/CatalogService.Domain/CatalogService.Domain.csproj src/CatalogService/CatalogService.Domain/
COPY src/CatalogService/CatalogService.Contracts/CatalogService.Contracts.csproj src/CatalogService/CatalogService.Contracts/
COPY src/CatalogService/CatalogService.Application/CatalogService.Application.csproj src/CatalogService/CatalogService.Application/
COPY src/CatalogService/CatalogService.Infrastructure/CatalogService.Infrastructure.csproj src/CatalogService/CatalogService.Infrastructure/
COPY src/CatalogService/CatalogService.Api/CatalogService.Api.csproj src/CatalogService/CatalogService.Api/
RUN dotnet restore src/CatalogService/CatalogService.Api/CatalogService.Api.csproj

COPY src/ApiCommon/ src/ApiCommon/
COPY src/Shop.Observability/ src/Shop.Observability/
COPY src/Shop.BuildingBlocks/ src/Shop.BuildingBlocks/
COPY src/Shop.Messaging.AzureServiceBus/ src/Shop.Messaging.AzureServiceBus/
COPY src/CatalogService/ src/CatalogService/
# The OpenAPI files are a by-product for developers and need the service to start; the running API serves the same documents.
RUN dotnet publish src/CatalogService/CatalogService.Api/CatalogService.Api.csproj \
    -c Release -o /app --no-restore -p:UseAppHost=false -p:OpenApiGenerateDocumentsOnBuild=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
# The non-root user of the base image; it can listen on 8080, the default port of the image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CatalogService.Api.dll"]
