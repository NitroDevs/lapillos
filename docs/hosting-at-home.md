# Hosting at home

Lapillos can run on a computer at home, such as a home lab server, for the people on the same network. `compose.yaml`
builds the image from this repo, since none is published, keeps the database in a Docker volume, and makes the app
reachable on port 8080 of that computer.

**What this setup is.** There is no sign-in. `compose.yaml` turns off the server's check of Cloudflare Access, which
the image otherwise turns on, as there is no Access at home. Everyone who can reach the port shares one set of
journeys and one AI key, and can read, export and delete any journey, and switch the AI model. The only limit on
spending is the writing limit, 300 requests an hour and 6 at once for everyone together, so give Lapillos its own
project with a monthly budget, as in [Costs and limits](costs-and-limits.md). It is plain HTTP, not HTTPS, so anyone
on the network can read what passes between a browser and the server. **Keep it off the public internet**: don't
forward the port on your router. To reach it from outside your home, use the Cloudflare Tunnel and Access setup in
[Deploying](deploying.md), never a tunnel to this setup alone, which has no sign-in, and turn the server's Access check back on with
`SignIn__Mode=Access`, `SignIn__PublicUrl` and Access's settings in `.env`, then take the setup link from
`docker compose logs` to become the first admin, as in [Deploying](deploying.md#first-deploy).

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

The images readers and agents keep with their journeys, their [Assets](using-the-app.md#assets), are files beside the
database, in `/data/lapillos-assets`: one folder for each journey that has any, and each file named by its Asset's id.
The setting `Assets:Folder` (`Assets__Folder`) names another folder, and `Assets:TotalMegabytes` (200) is the most they
may take together. A journey's folder goes when the journey is deleted. Copying the whole `/data` folder, as below,
copies them with the database.

Nothing copies it anywhere else, unless you turn on [Copies of the database](backups.md), which holds the Assets too and
works at home as on Fly, with the same settings in `.env`, or download a backup from the app's Menu. To make a copy by hand instead, stop the server first, so that the copy is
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

## Code from folders on this computer

Lapillos can read code from folders on the computer it runs on, as in [Sources](sources.md#a-folder-on-the-servers-disk).
The container can't see the computer's folders until they are mounted into it, so mount each one read-only, under
`/repos`, by adding a line to the `volumes` of the `lapillos` service in `compose.yaml`, as the commented one there
shows:

```yaml
    volumes:
      - data:/data
      - ~/code/lapillos:/repos/lapillos:ro
```

Then name the folders as the container sees them, in `.env`:

```bash
Sources__Git__Folders=/repos/lapillos
```

and run `docker compose up --detach` again. `:ro` makes the mount read-only, so nothing in the container can change
your code, whatever the server does. Mount only the folders you want read, not your whole home folder. The server runs
as its own user in the container, so on Linux the files need to be readable by every user, as files usually are. The
indexes it builds are kept in the database's volume, in `/data/git`, never in your folders.

## On a phone

Open the app's address in the phone's browser, and add it to the home screen as in
[Installing it on a phone](using-the-app.md#installing-it-on-a-phone). At a home address that starts with `http://`,
Android's Chrome makes only a shortcut, which opens in the browser: it installs an app only from an `https://` address.

## Getting a newer version

Get the new code, then build and start it:

```bash
git pull
RELEASE=$(git describe --tags) docker compose up --detach --build
```

`RELEASE` is optional: it names the version for the Menu, which links to its release notes.

If the new version stores journeys differently, it can't use the database the old one made. It leaves that database
as it is, and the web app asks whether to delete it or rename it, starting a new one either way, as in
[Database versions](database-versions.md). To have it rename the old one by itself, set `Database__WhenUnsupported=Rename`
in `.env`. To keep journeys you want to read later, export them before you pull, while the old version is still running.
