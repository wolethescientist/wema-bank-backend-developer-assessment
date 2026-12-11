# syntax=docker/dockerfile:1

# Build on the machine's own CPU architecture, even when the target is different.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore using only the project files, so this layer is reused until a dependency changes.
# The cache mount keeps downloaded NuGet packages between builds.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Wema.Onboarding.Domain/Wema.Onboarding.Domain.csproj src/Wema.Onboarding.Domain/
COPY src/Wema.Onboarding.Application/Wema.Onboarding.Application.csproj src/Wema.Onboarding.Application/
COPY src/Wema.Onboarding.Infrastructure/Wema.Onboarding.Infrastructure.csproj src/Wema.Onboarding.Infrastructure/
COPY src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj src/Wema.Onboarding.Api/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet restore src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj -a $TARGETARCH

# Code style is checked in CI, so it is switched off here to save build time.
COPY src/ src/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish src/Wema.Onboarding.Api/Wema.Onboarding.Api.csproj \
    --configuration Release \
    --no-restore \
    -a $TARGETARCH \
    --output /app/publish \
    /p:UseAppHost=false \
    /p:EnforceCodeStyleInBuild=false

# Chiseled image: no shell or package manager, runs as a non-root user.
# The "-extra" variant includes the ICU libraries SqlClient needs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Wema.Onboarding.Api.dll"]
