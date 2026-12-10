# Zharfa backend image — ASP.NET Core Web API (net10.0)
#
# The SDK stage runs on the build machine's own platform and publishes for the
# target one, so an Apple Silicon Mac builds the laptop's linux/amd64 image
# without emulating the SDK (deploy/release/build-release.sh).
# ZHARFA_VERSION is the release version reported by /api/health (default 0.0.0-dev).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG ZHARFA_VERSION=0.0.0-dev
WORKDIR /src

COPY backend/Zharfa.Api/Zharfa.Api.csproj backend/Zharfa.Api/
RUN dotnet restore backend/Zharfa.Api/Zharfa.Api.csproj -a $TARGETARCH

COPY backend/ backend/
RUN dotnet publish backend/Zharfa.Api/Zharfa.Api.csproj -c Release -a $TARGETARCH --no-restore \
    --self-contained false -p:Version=$ZHARFA_VERSION -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG ZHARFA_VERSION=0.0.0-dev
LABEL org.opencontainers.image.title="zharfa-api" \
      org.opencontainers.image.version="$ZHARFA_VERSION"
WORKDIR /app
COPY --from=build /app/publish .
# Ship SQL migrations and seed scripts for forward-only database migration at API startup
COPY db/ /app/db/
EXPOSE 8080
ENTRYPOINT ["dotnet", "Zharfa.Api.dll"]
