# Node 24 matches the engines range in package.json (>=24 <26). The build ran on
# Node 22 before, outside the range the project declares. Pinned by digest so a
# rebuild of a given commit cannot pick up a different base.
FROM node:24-slim@sha256:c86ecead9e55a5210ac1727de38a4ca840bf03dcaf34dc9749addbf383b1920c AS build
WORKDIR /app

# Install Bun
ENV BUN_INSTALL=/root/.bun
ENV PATH=$BUN_INSTALL/bin:$PATH
RUN apt-get update \
	&& apt-get install -y --no-install-recommends curl ca-certificates unzip \
	&& rm -rf /var/lib/apt/lists/* \
	&& curl -fsSL https://bun.sh/install | bash -s -- bun-v1.3.11

# Copy the package.json and bun.lock files
COPY package.json bun.lock ./
COPY src/frontend/intelibill/package.json src/frontend/intelibill/
COPY src/frontend/licensing/package.json src/frontend/licensing/
COPY src/frontend/shared/api/package.json src/frontend/shared/api/
COPY src/frontend/shared/ui/package.json src/frontend/shared/ui/

# Install dependencies using Bun
RUN bun install --frozen-lockfile

# Copy the rest of the frontend source code
COPY src/frontend/shared/ src/frontend/shared/
COPY src/frontend/intelibill/ src/frontend/intelibill/
WORKDIR /app/src/frontend/intelibill

# Build the Angular application for production
RUN bun run build

# Node, not Bun, runs the server. It proxies /hubs to the API, and proxying a
# WebSocket upgrade means hijacking the raw socket: under Bun that handshake
# returns nothing, so every SignalR connection fails. Verified both ways against
# the built bundle -- Node answers 101, Bun answers nothing. Bun stays in the
# build stage, where it installs and builds correctly.
FROM node:24-slim@sha256:c86ecead9e55a5210ac1727de38a4ca840bf03dcaf34dc9749addbf383b1920c AS runtime
WORKDIR /app

# The bundled server needs the Node executable only. Remove npm from the final
# image so its unused package-management dependencies do not add attack surface.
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

# The build bundles express and the proxy into server.mjs, leaving only Node
# built-ins external, so the runtime image needs neither package.json nor
# node_modules.
COPY --from=build /app/src/frontend/intelibill/dist /app/dist

ENV NODE_ENV=production \
    PORT=4000

EXPOSE 4000

# Shipped by the Node image; the server only reads from /app/dist.
USER node

CMD ["node", "dist/INVENTORY/server/server.mjs"]
