# Hosting at home

Lapillos can run on a computer at home, such as a home lab server, for the people on the same network. `compose.yaml`
builds the image from this repo, since none is published, keeps the database in a Docker volume, and makes the app
reachable on port 8080 of that computer.

**What this setup is.** There is no sign-in. `compose.yaml` turns off the server's check of Cloudflare Access, which
the image otherwise turns on, as there is no Access at home. Everyone who can reach the port shares one set of
journeys and one AI key, and can read, export and delete any journey, and switch the AI model. The only limit on
spending is the writing limit, 60 requests an hour and 4 at once for everyone together, so give Lapillos its own
project with a monthly budget, as in [Costs and limits](costs-and-limits.md). It is plain HTTP, not HTTPS, so anyone
on the network can read what passes between a browser and the server. **Keep it off the public internet**: don't
forward the port on your router. To reach it from outside your home, use the Cloudflare Tunnel and Access setup in
[Deploying](deploying.md), never a tunnel alone, and turn the server's Access check back on with
`Access__Enabled=true` and Access's settings in `.env`.

You need Docker with Compose 2.24 or later (Docker Desktop, or Docker Engine with the compose plugin), git, and an
API key for one AI provider.

## Setting it up

1. Get the code and make your settings file:

   ```bash
   git clone https://github.com/NitroDevs/lapillos.git
   cd lapillos
   cp .env.example .env
   ```

2. In `.env`, set `OpenAI__ApiKey`, or another provider's key as in [AI providers](ai-providers.md), and set
   `AllowedHosts` to every name and address people will type to reach it, separated by semicolons, without `http://`
   or the port: for example `localhost;homelab.local;192.168.1.20`. The server refuses a request for any other name,
   with "Bad Request". This also guards against some attacks from other websites open in the same browser, so the
   server won't start with `*`. It also refuses api requests that other websites' pages make. Git ignores `.env`, and
   it is not copied into the image.
3. Build and start it:

   ```bash
   docker compose up --detach --build
   ```

4. Open `http://<the computer's name or address>:8080` on a phone or another computer. If it doesn't load, check the
   name is in `AllowedHosts`, and that the computer's firewall lets in port 8080. `docker compose logs` shows the
   server.

It starts again by itself when Docker does, such as after the computer restarts, as long as Docker starts with the
computer, and unless you stopped it with `docker compose stop` or `down`. To use another port, set `LAPILLOS_PORT` in
`.env`. To try it first without a key, set `LanguageModel=Scripted` there instead.

## Where the journeys are kept

The database is in the Docker volume `lapillos_data`, mounted at `/data` in the container. It stays when the container
is stopped, removed or rebuilt. `docker compose down --volumes` deletes it, and every journey with it.

Nothing copies it anywhere else, unless you turn on [Copies of the database](backups.md), which works at home as on
Fly, with the same settings in `.env`. To make a copy by hand instead, stop the server first, so that the copy is
complete, then copy the whole folder:

```bash
docker compose stop
docker compose cp lapillos:/data ./lapillos-copy
docker compose start
```

To put a copy back, replacing everything saved since:

```bash
docker compose down --volumes
docker compose create
docker compose cp ./lapillos-copy/. lapillos:/data
docker compose start
```

## Getting a newer version

Get the new code, and see whether it changes what is stored:

```bash
git pull
git diff --stat ORIG_HEAD HEAD -- src/Lapillos/Migrations
```

If that lists nothing, build and start the new version:

```bash
docker compose up --detach --build
```

If it lists files, the saved journeys can't be kept. While Lapillos is a prototype, a change to what is stored
replaces the database's single migration, with no way to upgrade a database made before it (see
[the database](development.md#database)). With the old database, the new server stops as it starts, and Docker keeps
restarting it. The old version is still running, so export any journey you want to read later now, then delete the
database and start the new version:

```bash
docker compose down --volumes
docker compose up --detach --build
```

Instructions for upgrading without losing journeys come once migrations are kept from one version to the next.
