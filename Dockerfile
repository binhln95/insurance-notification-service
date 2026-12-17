# syntax=docker/dockerfile:1

# Build with the SDK pinned in global.json (10.0.4xx); it compiles the net8.0 projects.
# The runtime stage below stays on ASP.NET Core 8, the framework the app targets.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first to leverage layer caching
COPY global.json Directory.Build.props ./
COPY src/NotificationService.Api/NotificationService.Api.csproj src/NotificationService.Api/
COPY src/NotificationService.Application/NotificationService.Application.csproj src/NotificationService.Application/
COPY src/NotificationService.Domain/NotificationService.Domain.csproj src/NotificationService.Domain/
COPY src/NotificationService.Infrastructure/NotificationService.Infrastructure.csproj src/NotificationService.Infrastructure/
RUN dotnet restore src/NotificationService.Api/NotificationService.Api.csproj

COPY src/ src/
RUN dotnet publish src/NotificationService.Api/NotificationService.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "NotificationService.Api.dll"]
