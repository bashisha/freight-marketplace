# Build from the api/ folder:  docker build -t freight-api .
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY src/Freight.Api/Freight.Api.csproj src/Freight.Api/
RUN dotnet restore src/Freight.Api/Freight.Api.csproj
COPY src/ src/
RUN dotnet publish src/Freight.Api/Freight.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
# The aspnet image ships a non-root "app" user. Health: point the platform probe (e.g. Azure Container Apps) at GET /health.
USER app
ENTRYPOINT ["dotnet", "Freight.Api.dll"]
