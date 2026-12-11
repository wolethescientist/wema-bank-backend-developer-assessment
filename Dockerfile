# syntax=docker/dockerfile:1

# ---- Build ----------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, using only project files, so the NuGet layer is cached until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Wema.Onboarding.Domain/Wema.Onboarding.Domain.csproj src/Wema.Onboarding.Domain/
COPY src/Wema.Onboarding.Application/Wema.Onboarding.Application.csproj src/Wema.Onboarding.Application/
COPY src/Wema.Onboarding.Infrastructure/Wema.Onboarding.Infrastructure.csproj src/Wema.Onboarding.Infrastructure/
COPY src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj src/Wema.Onboarding.Api/
RUN dotnet restore src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj

COPY src/ src/
RUN dotnet publish src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

# ---- Runtime --------------------------------------------------------------
# Chiseled Ubuntu: no shell or package manager, runs as a non-root user by default, much smaller attack surface.
# The "-extra" variant includes ICU and tzdata, which SqlClient needs for culture-aware data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=1
EXPOSE 8080

ENTRYPOINT ["dotnet", "Wema.Onboarding.Api.dll"]
