# Pelican Panel Deployment (`deploy/pelican/`)

Single-container deployment (`ghcr.io/thepjotyr/bingo-pelican:latest`) for Pelican Panel. Everything runs inside one `.NET 10` process (REST API, SignalR WebSockets, scheduled session runner, and the built React SPA) backed by SQLite in `/home/container/data/bingo.db`.

---

## 1. Pelican Panel Setup

1. Import `deploy/pelican/egg-bingo.json` into Pelican Panel.
2. Create a server using `ghcr.io/thepjotyr/bingo-pelican:latest` with one allocated port on `172.18.0.1` (e.g., `25660`).
3. Set Startup variables:
   - `BINGO_PUBLIC_ORIGIN`: `https://bingo.example.com`
   - `BINGO_TIMEZONE`: `Europe/Warsaw`
   - `BINGO_ADMIN_USERNAME`: `admin`
   - `BINGO_ADMIN_PASSWORD`: `<strong-password>` (used only on first boot when no admin exists)
   - `BINGO_ALLOW_ROOM_CREATION`: `0` (admin-only) or `1` (any user)
4. Start the server. The console will print `Bingo is ready` once `/health/ready` responds.

---

## 2. Host Nginx Setup (`~/add_service.sh` + WebSocket/CSP)

Run on the VPS:

```bash
sudo ~/add_service.sh bingo.example.com <ALLOCATED_PORT>
```

Make sure the Nginx site config forwards WebSockets for SignalR (`/hubs/room`) and allows `wss:` in `Content-Security-Policy`:

```nginx
location / {
    proxy_pass http://172.18.0.1:<ALLOCATED_PORT>;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_set_header Host $host;
    proxy_set_header X-Real-IP $remote_addr;
    proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto $scheme;
}
```

If `add_service.sh` sets a strict `Content-Security-Policy`, ensure `connect-src 'self' wss:;` is included so SignalR can connect over `wss://`. Then reload Nginx: `sudo nginx -t && sudo systemctl reload nginx`.

---

## 3. Updates

- **Docker image:** Pull/restart in Pelican, or build directly on the VPS with `bash deploy/pelican/build-on-wings.sh`.
- **Self-update (`BINGO_SELF_UPDATE=1`):** On restart, `entrypoint.sh` checks `BINGO_GITHUB_REPO` (`releases/latest`) for `bingo-pelican-linux-arm64.tar.gz` + `.sha256`, verifies the checksum, and swaps `/home/container/app/` atomically. Set `BINGO_UPDATE_TOKEN` if the repo is private.

On every start (and before migrations), `entrypoint.sh` runs an online SQLite backup into `/home/container/data/backups/`.

---

## 4. Pelican Console Commands

Type directly into the Pelican server console:

- `help` — list commands
- `status` — show data directory, user, room, and open session counts
- `backup` — trigger an immediate online SQLite backup
- `user create <username> [--admin] [--password <pw>] [--display <name>]`
- `user password <username> [--password <pw>]`
- `admin grant <username>` / `admin revoke <username>`
- `invite create <room-slug> [--uses N] [--days N]`
- `session open <room-slug>` / `session close <room-slug>`
- `restart` — restart the API process without restarting the container
