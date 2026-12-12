# Licensing API image. Same digest-pinned SDK/runtime as the merchant API image;
# refresh them together, in a reviewed commit.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /app

COPY ["global.json", "./"]
COPY [".editorconfig", "Directory.Build.targets", "./"]
COPY ["scripts/quality/SourceSizeAnalyzer.cs", "scripts/quality/"]
COPY ["Directory.Build.props", "./"]
COPY ["Directory.Packages.props", "./"]

# Every project in the API's reference closure, licensing and shared, before
# restore, so a shared project edit invalidates this layer for both images.
COPY ["src/backend/licensing/Intelibill.Licensing.Api/Intelibill.Licensing.Api.csproj", "src/backend/licensing/Intelibill.Licensing.Api/"]
COPY ["src/backend/licensing/Intelibill.Licensing.Application/Intelibill.Licensing.Application.csproj", "src/backend/licensing/Intelibill.Licensing.Application/"]
COPY ["src/backend/licensing/Intelibill.Licensing.Domain/Intelibill.Licensing.Domain.csproj", "src/backend/licensing/Intelibill.Licensing.Domain/"]
COPY ["src/backend/licensing/Intelibill.Licensing.Infrastructure/Intelibill.Licensing.Infrastructure.csproj", "src/backend/licensing/Intelibill.Licensing.Infrastructure/"]
COPY ["src/backend/shared/Intelibill.Shared.Web/Intelibill.Shared.Web.csproj", "src/backend/shared/Intelibill.Shared.Web/"]
COPY ["src/backend/shared/Intelibill.Shared.Contracts/Intelibill.Shared.Contracts.csproj", "src/backend/shared/Intelibill.Shared.Contracts/"]
COPY ["src/backend/shared/Intelibill.Shared.Security/Intelibill.Shared.Security.csproj", "src/backend/shared/Intelibill.Shared.Security/"]
ARG TARGETARCH
RUN case "$TARGETARCH" in \
        amd64) echo linux-x64 ;; \
        arm64) echo linux-arm64 ;; \
        *) echo "Unsupported architecture: $TARGETARCH" >&2; exit 1 ;; \
    esac > /tmp/rid
RUN dotnet restore -r "$(cat /tmp/rid)" "src/backend/licensing/Intelibill.Licensing.Api/Intelibill.Licensing.Api.csproj"

COPY ["src/backend/licensing/", "src/backend/licensing/"]
COPY ["src/backend/shared/", "src/backend/shared/"]

# Production loads only pre-generated Wolverine handlers, so generate them before publishing, as the merchant
# image does. The output is compiled into the published assembly and never committed.
WORKDIR "/app/src/backend/licensing/Intelibill.Licensing.Api"
RUN dotnet run --no-launch-profile --no-restore -c Release -- codegen write \
    && dotnet publish "Intelibill.Licensing.Api.csproj" --no-restore -c Release -r "$(cat /tmp/rid)" \
        -o /app/publish -p:UseAppHost=false -p:SatelliteResourceLanguages=en

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:ec42ae2b180bd5ac1bb71d9aa746edacde13428a75ebc4d859917742a63edc30 AS runtime
WORKDIR /app

# libgssapi-krb5-2 is a PostgreSQL connectivity dependency; curl serves the
# container health check. Upgrade glibc packages until the pinned base digest
# includes CVE-2026-136270.
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends libgssapi-krb5-2 curl \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends --only-upgrade \
        libc-bin libc-gconv-modules-extra libc6 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Production unless the deployment says otherwise; the local stack states
# Development explicitly. The API never migrates: schema belongs to the
# licensing migration image (Dockerfile.migrate).
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

RUN install -d -m 0700 -o "$APP_UID" /var/lib/intelibill/licensing-keys

USER $APP_UID

ENTRYPOINT ["dotnet", "Intelibill.Licensing.Api.dll"]
