# Admin web image. Same digest-pinned Node 24 base and Bun 1.3.11 as the
# merchant web image, built from the root Bun workspace so a shared package
# resolves to the same lockfile entry in both.
FROM node:24-slim@sha256:c86ecead9e55a5210ac1727de38a4ca840bf03dcaf34dc9749addbf383b1920c AS build
WORKDIR /app

ENV BUN_INSTALL=/root/.bun
ENV PATH=$BUN_INSTALL/bin:$PATH
RUN apt-get update \
	&& apt-get install -y --no-install-recommends curl ca-certificates unzip \
	&& rm -rf /var/lib/apt/lists/* \
	&& curl -fsSL https://bun.sh/install | bash -s -- bun-v1.3.11

# Every workspace manifest and the root lockfile arrive before the frozen
# install; the install is the same one the merchant image runs.
COPY package.json bun.lock ./
COPY src/frontend/intelibill/package.json src/frontend/intelibill/
COPY src/frontend/licensing/package.json src/frontend/licensing/
COPY src/frontend/shared/api/package.json src/frontend/shared/api/
COPY src/frontend/shared/ui/package.json src/frontend/shared/ui/

RUN bun install --frozen-lockfile

COPY src/frontend/shared/ src/frontend/shared/
COPY src/frontend/licensing/ src/frontend/licensing/
WORKDIR /app/src/frontend/licensing

RUN bun run build

# The runtime is server.mjs on Node built-ins: static files, client-side route
# fallback and a proxy for /api/admin only. No service worker ships here.
FROM node:24-slim@sha256:c86ecead9e55a5210ac1727de38a4ca840bf03dcaf34dc9749addbf383b1920c AS runtime
WORKDIR /app

# Node only: npm and its dependency tree are removed before the user switch.
# Upgrade packages that the pinned base still ships with CVE-2026-109518,
# CVE-2025-6020, CVE-2026-124851, CVE-2026-85091, CVE-2026-136270, or
# CVE-2026-53613. Drop each upgrade once the base digest includes its fix.
RUN apt-get update \
	&& DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends --only-upgrade \
		apt bsdutils libapt-pkg6.0 libblkid1 libc-bin libc6 libmount1 libpam-modules libpam-modules-bin \
		libpam-runtime libpam0g libsmartcols1 libuuid1 libzstd1 mount util-linux util-linux-extra zlib1g \
	&& rm -rf /var/lib/apt/lists/* \
	&& rm -rf /usr/local/lib/node_modules/npm \
	&& rm -f /usr/local/bin/npm /usr/local/bin/npx

COPY --from=build /app/src/frontend/licensing/dist/ADMIN/browser /app/browser
COPY src/frontend/licensing/server.mjs /app/server.mjs

ENV NODE_ENV=production \
    PORT=4000

EXPOSE 4000

USER node

CMD ["node", "server.mjs"]
