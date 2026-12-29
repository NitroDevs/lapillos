# Lapillos in one container: the server, the built web app, and cloudflared, the program that connects it to a
# Cloudflare Tunnel. By default the server listens only on localhost inside the container, so only the tunnel reaches
# it. compose.yaml changes that, to reach it on a home network instead, and fly.toml, for Fly's own proxy.
# docs/deploying.md and docs/hosting-at-home.md say how to run it.

# Each image is pinned by its digest, which names its exact content: a tag can be moved to something else. Dependabot
# proposes new ones.

# The web app, built to static files. .npmrc holds the rules for installing packages.
FROM node:26.15.1-slim@sha256:a74d637856659a6f5bb7e8e815a0c9c0be1901711ae0d0279c1e8a53e8d0c27e AS web
WORKDIR /src/web
COPY src/web/package.json src/web/package-lock.json src/web/.npmrc ./
RUN npm ci
COPY src/web/ ./
# The release this is, such as v2026.12.25, which the app links to: git, which would say, is not in the image.
ARG RELEASE=
RUN RELEASE="$RELEASE" npm run build

# The server.
FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS server
WORKDIR /src
COPY global.json nuget.config .editorconfig Directory.Build.props Directory.Packages.props ./
COPY src/Lapillos/Lapillos.csproj src/Lapillos/packages.lock.json src/Lapillos/
RUN dotnet restore src/Lapillos/Lapillos.csproj --locked-mode
COPY src/Lapillos/ src/Lapillos/
# The example journey, which is built into the server, and leads to this release's documentation.
COPY docs/example/ docs/example/
COPY docs/screenshots/ docs/screenshots/
ARG RELEASE=
RUN RELEASE="$RELEASE" dotnet publish src/Lapillos/Lapillos.csproj --configuration Release --no-restore --output /app

# The tunnel program, at a version chosen on purpose rather than whatever is newest.
FROM cloudflare/cloudflared:2026.12.2@sha256:1984c699f48667554b8249e4f4953bf3d217ec20a9f6974a3770fb79712087e4 AS cloudflared

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60
WORKDIR /app
COPY --from=cloudflared /usr/local/bin/cloudflared /usr/local/bin/cloudflared
COPY --from=server /app ./
COPY --from=web /src/web/dist ./wwwroot
COPY --chmod=755 deploy/start.sh /usr/local/bin/lapillos-start
COPY --chmod=755 deploy/restore.sh /usr/local/bin/lapillos-restore
# localhost only: nothing outside the container can reach the server, except through the tunnel.
# The database goes on the disk mounted at /data.
# Sign-in is by Cloudflare Access: the server checks Access's token on every request, and won't start until
# Access__TeamDomain, Access__Audience and SignIn__PublicUrl are set. Only a setup without Access, such as compose.yaml
# at home, changes the mode.
ENV ASPNETCORE_URLS=http://localhost:8080 \
    Database__Path=/data/lapillos.db \
    SignIn__Mode=Access
# The database lives here. Docker keeps an anonymous volume here when nothing else is mounted, so the journeys survive
# a restart, though not removing the container. compose.yaml mounts a named volume, and Fly its disk.
VOLUME /data
# Starts as root only to hand /data to the app user, then runs both programs as that user.
ENTRYPOINT ["lapillos-start"]
