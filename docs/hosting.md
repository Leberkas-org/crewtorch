# Hosting a Crewtorch server

You need a Linux host with Docker, a domain that points to it, and about 1 GB of free memory. Plan disk space for your saves: a 30 MB save with its history usually stays below 1 GB.

## Setup

1. Get the source and go to the example: `git clone <repository> crewtorch && cd crewtorch/deploy`
2. Copy the settings: `cp .env.example .env`
3. Fill in `.env`: your domain and your [SteamID64](https://help.steampowered.com/en/faqs/view/2816-BE67-5B69-0FEC) in `CREWTORCH_SERVER_ADMINS`.
4. Set `CREWTORCH_IMAGE` in `.env` to `ghcr.io/<owner>/crewtorch-server:<version>`. To build the image yourself, leave it as it is and run `docker build -t crewtorch-server:local -f ../src/Crewtorch.Server/Dockerfile ..`
5. Start it.
   - **Traefik already runs on this host:** set `TRAEFIK_NETWORK`, `TRAEFIK_ENTRYPOINT` and `TRAEFIK_CERT_RESOLVER` to the names your Traefik uses, then `docker compose up -d`.
   - **No Traefik yet:** set `ACME_EMAIL` and `COMPOSE_FILE=compose.yaml:traefik.yaml` in `.env`, then `docker compose up -d`. Ports 80 and 443 must be free.
6. Open `https://<your domain>/health`. It shows `"status":"ok"`.

In the app, enter `https://<your domain>` and sign in with Steam. Then create a crew and invite your friends.

## Settings

All of them go into `.env`. Run `docker compose up -d` afterwards.

- `CREWTORCH_SERVER_ADMINS`: who may create crews.
- `CREWTORCH_ANYONE_CAN_CREATE_GROUPS`: `true` lets every Steam user create crews. Leave it off on a private server.
- `CREWTORCH_KEEP_RUNS`: how many play sessions of a save are kept. Default 10.
- `CREWTORCH_KEEP_SIDE_COPY_DAYS`: how long versions that were not continued are kept. Default 30.
- `CREWTORCH_MAX_VERSION_MB`: the largest save. Default 1024.
- `CREWTORCH_GROUP_LIMIT_MB`: storage per crew. Default 20480.
- `CREWTORCH_STEAM_API_KEY`: use the names from Steam instead of names players choose.
- `CREWTORCH_IMPRINT`: your name, address and mail address, with `\n` for a new line. The server then has an Impressum and a privacy policy. Have them checked if you depend on them.
- `CREWTORCH_PRIVACY`: added to the privacy policy, such as your hosting company, backups and logs of your proxy.
- Both can be a web address instead, if you have pages of your own.
- `CREWTORCH_TRUSTED_PROXIES`: only needed when the log says that your proxy is not listed.

## Backup

The server stops for a moment, so that everything in the backup belongs together. Apps wait and continue on their own.

```sh
docker compose stop server
docker compose exec -T db mongodump --quiet --db crewtorch --archive --gzip > crewtorch-$(date +%F).gz
docker compose start server
```

Copy the file to another machine, and try a restore from time to time.

## Restore

On the same or a new host, after step 4 of the setup:

```sh
docker compose up -d --wait db
docker compose exec -T db mongorestore --quiet --drop --archive --gzip < crewtorch-2027-01-31.gz
docker compose run --rm server check-data
docker compose up -d
```

`check-data` reads every save completely and names every version that is not intact. If players have saved since the backup, their app offers to upload the newer save.

## Update

Make a backup, then `git pull`, set the new version in `CREWTORCH_IMAGE` (or build the image again) and run `docker compose up -d`.
