# HSN Finder API image. Same digest-pinned SDK/runtime as the merchant and
# licensing API images; refresh them together, in a reviewed commit. Build with
# the repository root as the context. The service has its own
# Directory.Build.props / Directory.Packages.props, so the root ones are not
# copied. appsettings.secrets.json is excluded by .dockerignore and must stay
# out of the image: it would override environment variables at startup.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:2794448a07118a6eaf00f29ab5d2bf44928517ce5ff86505a63a69230374f599 AS build
WORKDIR /app

COPY ["global.json", "./"]
COPY ["src/backend/hsn-finder-ai/Directory.Build.props", "src/backend/hsn-finder-ai/"]
COPY ["src/backend/hsn-finder-ai/Directory.Packages.props", "src/backend/hsn-finder-ai/"]
COPY ["src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj", "src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/"]
RUN dotnet restore "src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj"

COPY ["src/backend/hsn-finder-ai/", "src/backend/hsn-finder-ai/"]

WORKDIR "/app/src/backend/hsn-finder-ai/Sankra.HsnFinder.Api"
RUN dotnet publish "HsnFinder.Api.csproj" --no-restore -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:ca396ece3f2a2e62c7a03f1d7d710b8bc7e8c9dea5597d091178d9f5bfca13f0 AS runtime
WORKDIR /app

# curl serves the container health check. The service has no database, so no
# PostgreSQL client library is needed. Upgrade glibc packages until the pinned
# base digest includes CVE-2026-136270.
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends curl \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends --only-upgrade \
        libc-bin libc-gconv-modules-extra libc6 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Production unless the deployment says otherwise; the local stack states
# Development explicitly. Provider key and model come from the environment.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

USER $APP_UID

ENTRYPOINT ["dotnet", "HsnFinder.Api.dll"]
