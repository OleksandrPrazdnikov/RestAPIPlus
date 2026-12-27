# Image of the Cart Service. The build context is the repository root, because the service shares projects and
# build settings with the others:
#   docker build -f src/CartService/CartService.Api/Dockerfile -t restapiplus/cart-service .
# docker-compose.yml does the same, see docs/en/12-containerized-services.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# The project files first: the restored packages stay in the layer cache until a reference changes.
COPY .editorconfig Directory.Build.props Directory.Packages.props ./
COPY src/ApiCommon/ApiCommon.csproj src/ApiCommon/
COPY src/Shop.Observability/Shop.Observability.csproj src/Shop.Observability/
COPY src/Shop.BuildingBlocks/Shop.BuildingBlocks.csproj src/Shop.BuildingBlocks/
COPY src/Shop.Messaging.AzureServiceBus/Shop.Messaging.AzureServiceBus.csproj src/Shop.Messaging.AzureServiceBus/
COPY src/CatalogService/CatalogService.Contracts/CatalogService.Contracts.csproj src/CatalogService/CatalogService.Contracts/
COPY src/CartService/CartService.Domain/CartService.Domain.csproj src/CartService/CartService.Domain/
COPY src/CartService/CartService.Application/CartService.Application.csproj src/CartService/CartService.Application/
COPY src/CartService/CartService.Infrastructure/CartService.Infrastructure.csproj src/CartService/CartService.Infrastructure/
COPY src/CartService/CartService.Grpc.Contracts/CartService.Grpc.Contracts.csproj src/CartService/CartService.Grpc.Contracts/
COPY src/CartService/CartService.Api/CartService.Api.csproj src/CartService/CartService.Api/
RUN dotnet restore src/CartService/CartService.Api/CartService.Api.csproj

COPY src/ApiCommon/ src/ApiCommon/
COPY src/Shop.Observability/ src/Shop.Observability/
COPY src/Shop.BuildingBlocks/ src/Shop.BuildingBlocks/
COPY src/Shop.Messaging.AzureServiceBus/ src/Shop.Messaging.AzureServiceBus/
# The only part of the Catalog Service the cart knows: the contract of its events.
COPY src/CatalogService/CatalogService.Contracts/ src/CatalogService/CatalogService.Contracts/
COPY src/CartService/ src/CartService/
# The OpenAPI files are a by-product for developers and need the service to start; the running API serves the same documents.
RUN dotnet publish src/CartService/CartService.Api/CartService.Api.csproj \
    -c Release -o /app --no-restore -p:UseAppHost=false -p:OpenApiGenerateDocumentsOnBuild=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
# REST (HTTP/1.1) on 8080, the default port of the image; gRPC (HTTP/2 without TLS, h2c) on 8081.
# These replace the localhost endpoints of appsettings.json.
ENV Kestrel__Endpoints__Http__Url=http://+:8080 \
    Kestrel__Endpoints__Grpc__Url=http://+:8081
# The non-root user of the base image; it can listen on ports above 1024.
USER $APP_UID
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "CartService.Api.dll"]
