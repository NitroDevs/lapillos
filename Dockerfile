# Lapillos in one container: the server, the built web app, and cloudflared, the program that connects it to a
# Cloudflare Tunnel. By default the server listens only on localhost inside the container, so only the tunnel reaches
# it. compose.yaml changes that, to reach it on a home network instead.
# The README's "Deploying" and "Hosting at home" sections say how to run it.

# The web app, built to static files.
FROM node:24-slim AS web
WORKDIR /src/web
COPY src/web/package.json src/web/package-lock.json ./
RUN npm ci
COPY src/web/ ./
RUN npm run build

# The server.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS server
WORKDIR /src
COPY src/Lapillos/Lapillos.csproj src/Lapillos/
RUN dotnet restore src/Lapillos/Lapillos.csproj
COPY src/Lapillos/ src/Lapillos/
RUN dotnet publish src/Lapillos/Lapillos.csproj --configuration Release --no-restore --output /app

# The tunnel program, at a version chosen on purpose rather than whatever is newest.
FROM cloudflare/cloudflared:2026.12.0 AS cloudflared

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=cloudflared /usr/local/bin/cloudflared /usr/local/bin/cloudflared
COPY --from=server /app ./
COPY --from=web /src/web/dist ./wwwroot
COPY --chmod=755 deploy/start.sh /usr/local/bin/lapillos-start
# localhost only: nothing outside the container can reach the server, except through the tunnel.
# The database goes on the disk mounted at /data.
# The server checks Cloudflare Access's token on every request, and won't start until Access__TeamDomain and
# Access__Audience are set. Only a setup without Access, such as compose.yaml at home, turns this off.
ENV ASPNETCORE_URLS=http://localhost:8080 \
    Database__Path=/data/lapillos.db \
    Access__Enabled=true
# The database lives here. Docker keeps an anonymous volume here when nothing else is mounted, so the journeys survive
# a restart, though not removing the container. compose.yaml mounts a named volume, and Fly its disk.
VOLUME /data
# Starts as root only to hand /data to the app user, then runs both programs as that user.
ENTRYPOINT ["lapillos-start"]
