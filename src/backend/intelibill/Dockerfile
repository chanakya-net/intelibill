# Base images are pinned by digest rather than the floating 11.0 tag. Two builds
# of the same commit must produce the same image, and a rollback to a recorded
# digest is only a rollback if the base cannot move underneath it. Refresh these
# deliberately, in a reviewed commit.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /app

# Copy the root-level property files for NuGet package management
COPY ["global.json", "./"]
COPY [".editorconfig", "Directory.Build.targets", "./"]
COPY ["scripts/quality/SourceSizeAnalyzer.cs", "scripts/quality/"]
COPY ["Directory.Build.props", "./"]
COPY ["Directory.Packages.props", "./"]

# Copy project files and restore dependencies
COPY ["src/backend/intelibill/Intelibill.Api/Intelibill.Api.csproj", "src/backend/intelibill/Intelibill.Api/"]
COPY ["src/backend/intelibill/Intelibill.Application/Intelibill.Application.csproj", "src/backend/intelibill/Intelibill.Application/"]
COPY ["src/backend/intelibill/Intelibill.Domain/Intelibill.Domain.csproj", "src/backend/intelibill/Intelibill.Domain/"]
COPY ["src/backend/intelibill/Intelibill.Infrastructure/Intelibill.Infrastructure.csproj", "src/backend/intelibill/Intelibill.Infrastructure/"]
COPY ["src/backend/shared/Intelibill.Shared.Web/Intelibill.Shared.Web.csproj", "src/backend/shared/Intelibill.Shared.Web/"]

# Restore NuGet packages
COPY ["src/backend/shared/Intelibill.Shared.Contracts/Intelibill.Shared.Contracts.csproj", "src/backend/shared/Intelibill.Shared.Contracts/"]
COPY ["src/backend/shared/Intelibill.Shared.Security/Intelibill.Shared.Security.csproj", "src/backend/shared/Intelibill.Shared.Security/"]
ARG TARGETARCH
RUN case "$TARGETARCH" in \
        amd64) echo linux-x64 ;; \
        arm64) echo linux-arm64 ;; \
        *) echo "Unsupported architecture: $TARGETARCH" >&2; exit 1 ;; \
    esac > /tmp/rid
RUN dotnet restore -r "$(cat /tmp/rid)" "src/backend/intelibill/Intelibill.Api/Intelibill.Api.csproj"

# Copy the rest of the backend source code
COPY ["src/backend/intelibill/", "src/backend/intelibill/"]
COPY ["src/backend/shared/", "src/backend/shared/"]

# Build and publish the API project
WORKDIR "/app/src/backend/intelibill/Intelibill.Api"
RUN dotnet run --no-launch-profile --no-restore -c Release -- codegen write \
    && dotnet publish "Intelibill.Api.csproj" --no-restore -c Release -r "$(cat /tmp/rid)" \
        -o /app/publish -p:UseAppHost=false -p:SatelliteResourceLanguages=en

# Use the ASP.NET 11.0 runtime for the final image
FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:ec42ae2b180bd5ac1bb71d9aa746edacde13428a75ebc4d859917742a63edc30 AS runtime
WORKDIR /app

# Installed before the user switch, which needs root. libgssapi-krb5-2 is a
# PostgreSQL connectivity dependency; curl serves the container health check.
# Upgrade glibc packages until the pinned base digest includes CVE-2026-136270.
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends libgssapi-krb5-2 curl \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends --only-upgrade \
        libc-bin libc-gconv-modules-extra libc6 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

# APP_UID is the non-root account the .NET base image already ships (1654).
# Nothing here writes to the filesystem and the schema belongs to the migration
# job, so the runtime never needs a privilege it cannot get back.
USER $APP_UID

# Run the app
ENTRYPOINT ["dotnet", "Intelibill.Api.dll"]
