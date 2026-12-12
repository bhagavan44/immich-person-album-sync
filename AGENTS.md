# AGENTS.md

A .NET 10 console app that adds the assets of recognised Immich people to albums. It runs once and exits; in Docker, cron runs it on a schedule.

## Layout

| Path | Contents |
| --- | --- |
| `AlbumSync/Program.cs` | Configuration, logging and command-line flags |
| `AlbumSync/Services/AlbumSyncService.cs` | Sync logic |
| `AlbumSync/Services/ImmichClient.cs` | Immich HTTP API calls |
| `AlbumSync/Auth/ImmichAuthHandler.cs` | Adds the `x-api-key` header |
| `AlbumSync/Models/` | Settings and data records |
| `AlbumSync.Tests/` | xUnit tests |
| `docker/` | Dockerfile, compose file and cron entrypoint |
| `.github/workflows/` | `ci.yml` (build and test), `docker.yml` (publish image) |

## Commands

Run from the repository root.

```bash
dotnet restore AlbumSync.sln
dotnet build AlbumSync.sln --configuration Release --no-restore
dotnet test AlbumSync.sln --configuration Release --no-build
docker build -f docker/Dockerfile -t immich-album-sync .
```

Run the build and tests before calling a change complete. No separate lint step is configured.

To run the app: `dotnet run --project AlbumSync -- --dry-run`. Other flags are `--list-people`, `--list-albums` and `--list-all`.

A run without `--dry-run` changes albums on the configured Immich server. Use `--dry-run` unless the user asks for a real sync.

## Configuration

Settings load in this order, later sources winning:

1. `appsettings.json` (required, tracked, placeholders only)
2. `appsettings.development.json` (optional, git-ignored, for local secrets)
3. Environment variables, for example `Immich__ApiKey`

The models in `AlbumSync/Models/` define the schema: `Immich.BaseUrl`, `Immich.ApiKey`, `Immich.RequestTimeoutSeconds`, `SyncRules[].{PersonId, AlbumId, Name}` and `Options.{DryRun, BatchSize}`. The example in `README.md` is out of date (`ApiUrl`, `AlbumIds`); do not copy it.

Never commit API keys. `AlbumSync/.env` is tracked, so do not put secrets in it.

## Behaviour to preserve

- Sync only adds assets. It never removes them from an album.
- Re-running is safe: only assets missing from the album are added, in batches of `BatchSize`.
- Dry run makes no changes.
- Both Immich response shapes work: album details with `assets`, and Immich v3, which omits them and needs `/api/search/metadata`.
- Search results are paged. `nextPage` may arrive as a string, and a page number that does not advance is an error.

## Code conventions

- File-scoped namespaces under `ImmichAlbumSync`, nullable reference types, primary constructors and collection expressions.
- JSON from Immich is read with `System.Text.Json` (`JsonDocument`).
- Tests fake Immich with an `HttpMessageHandler`; they need no live server. Add tests for changes to sync or API behaviour.

## Docker

- The image is built for `linux/amd64` and `linux/arm64`.
- `SYNC_CRON` sets the schedule and `SYNC_ARGS` passes CLI flags.
- `docker/entrypoint.sh` must keep LF line endings. A checkout with `core.autocrlf=true` can convert it to CRLF, which breaks the container.
- There is no `.dockerignore`, so a local `appsettings.development.json` is copied into a locally built image. Do not share such an image.

## CI and releases

- `ci.yml` runs on pull requests and on pushes to `main`.
- `docker.yml` publishes to GHCR when a GitHub release is published. `latest` moves only for releases that are not prereleases.
- Make changes on a branch and merge to `main` through a pull request.
