# Image of the API gateway (Ocelot). The build context is the repository root, like for the services:
#   docker build -f src/ApiGateway/Dockerfile -t restapiplus/api-gateway .
# docker-compose.yml does the same, see docs/en/13-api-gateway.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

COPY .editorconfig Directory.Build.props Directory.Packages.props ./
COPY src/Shop.Observability/Shop.Observability.csproj src/Shop.Observability/
COPY src/ApiGateway/ApiGateway.csproj src/ApiGateway/
RUN dotnet restore src/ApiGateway/ApiGateway.csproj

COPY src/Shop.Observability/ src/Shop.Observability/
COPY src/ApiGateway/ src/ApiGateway/
RUN dotnet publish src/ApiGateway/ApiGateway.csproj -c Release -o /app --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
# The non-root user of the base image; it can listen on 8080, the default port of the image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ApiGateway.dll"]
