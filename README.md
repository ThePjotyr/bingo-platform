# Campaign Bingo

Lightweight self-hosted bingo platform for RPG groups, built with .NET 10, SQLite, SignalR, and React + Vite, packaged as a single Pelican Panel container.

## Features

- **Campaign Rooms:** Create a room per RPG campaign with its own entry pool, board size (3x3, 4x4, 5x5), optional free centre, time zone, and scoring weights.
- **Invite-Only Membership:** Players register with a room invite code (or redeem an invite while signed in) to join a room permanently.
- **Scheduled & Manual Sessions:** Configure recurring weekly slots per room (DST-safe in the room's time zone), plan one-off sessions, or open one manually at any time.
- **Shared Draw, Shuffled Cards:** Every session draws one random set of entries (avoiding repeats from the previous session when possible) and deals each player the same entries in their own shuffled layout.
- **Live Play & GM Verification:** Players mark their cards in real time over SignalR. GMs can reject individual marks or reject an entry for everyone, and bingos/points recalculate immediately.
- **Leaderboards & History:** Per-room leaderboards (all-time and 90-day, with trend sparklines), a global leaderboard scoped to shared rooms, and full session card history.

## Local Development

### Server (.NET 10)

```bash
cd server
dotnet run --project src/Bingo.Api --urls http://127.0.0.1:5080
```

Create an initial admin user via CLI:

```bash
dotnet run --project src/Bingo.Api -- cli user create admin --admin --password Password123!
```

### Frontend (Node 24)

```bash
cd frontend
npm install
npm run dev
```

Vite serves the app on `http://localhost:5173` and proxies `/api` and `/hubs` to `http://127.0.0.1:5080`.

## Deployment

See [deploy/pelican/README.md](deploy/pelican/README.md) for Pelican Panel egg setup, Nginx WebSocket/CSP configuration, self-updates, and console commands, or use `deploy/docker-compose.yml` for standalone Docker.
