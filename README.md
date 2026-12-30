# MyTeam

Team management app for wamkam.no (matches, attendance, members, news, fines).

## Stack

- **Server:** F# on ASP.NET Core (.NET 10, Giraffe), `src/server`
- **Client:** F# compiled to JS with Fable 4 + React 18, webpack 5, `src/client`. Older JS/CSS lives in `src/server/client`
- **Database:** SQL Server via EF Core. `DbContext` and migrations are C# in `src/database`
- **Build/deploy:** FAKE script (`build.fs`) → Docker image → Google Cloud Run

## Development runs against the production database

There is no separate dev database. Local development connects to production, so:

- Be careful with anything that writes: creating, editing or deleting data in the running app, `dotnet ef database update`, and new migrations.
- Every change must work with the latest `master` and not break it. Production runs `master` against the same database, so a schema or data change must be backward compatible. Prefer additive changes (new columns, nullable or not, or new tables). Don't rename or drop columns or tables, or tighten constraints, in the same release that stops using them. Split such changes across releases.

## Prerequisites

- .NET SDK 10.0.x (`global.json`), Node.js 22.15 or later and npm
- A SQL Server database, only for running the server. Building doesn't need one
- `gcloud` and Docker, only for the image and deploy targets

```
dotnet tool restore     # Fable, dotnet-ef, fantomas, femto
```

## Running locally

1. Build the frontend once (installs npm packages and writes `src/server/wwwroot/compiled`):
   ```
   ./build.sh --target Build-frontend
   ```
2. Set the connection string with user secrets (loaded in Development, registered in `Program.fs`). Ask the team for the production connection string:
   ```
   cd src/server
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=...;Database=...;User Id=...;Password=...;TrustServerCertificate=true"
   ```
   Environment variables also work, e.g. `ConnectionStrings__DefaultConnection`.
3. Apply migrations. Run this from `src/database`: `dotnet ef` reads the connection string from the `ConnectionStrings:DefaultConnection` environment variable, or from `src/server/appsettings.Development.json` if that file exists. It does not read user secrets.
   ```
   cd src/database
   dotnet ef database update
   ```
4. Run the server (the `server` launch profile sets `ASPNETCORE_ENVIRONMENT=Development`). It listens on http://localhost:5000:
   ```
   cd src/server
   dotnet run
   ```

### Watch mode

Use watch mode when testing changes, so they are picked up as you edit. Run each command in its own terminal, from the repository root:

```
dotnet watch --non-interactive --project src/server run --launch-profile server-readonly
npm --prefix src/server run watch    # JS/CSS
npm --prefix src/client run watch    # Fable client
```

The site is on http://localhost:5080. The `server-readonly` profile blocks database writes and skips migrations. An F# change on the server rebuilds and restarts it, which takes about 15 seconds. Reload the page to see any change.

### Settings

`ConnectionStrings:DefaultConnection` is the only required key. The rest have `dummy` placeholders in `appsettings.json`, and features that use them won't work until you set real values:

| Key | Needed for |
|---|---|
| `Authentication:Facebook:AppId`, `AppSecret` | Facebook login |
| `Integration:Cloudinary:ApiKey`, `ApiSecret` | Image uploads |
| `Integration:Resend:Key` | Sending email |
| `Logging:Slack:WebhookUrl` | Slack error logging |

Production reads the same keys as environment variables from Google Secret Manager (see `service.tmpl.yaml`). `DataProtection:*` is production-only and `AssetHashes:*` is written by the build.

## Build and deploy

```
./build.sh --target <Target>     # build.cmd on Windows
```

| Target | Use |
|---|---|
| `Build-frontend` | Install and build frontend assets |
| `Build-backend` | `dotnet build` of the server |
| `Publish` | Full build into `dist/`. What CI runs on branches |
| `Migrate-database` | Not in the default chain, and its `--startup-project src/server` argument fails because that project lacks `Microsoft.EntityFrameworkCore.Design`. Use the manual command in Running locally |

Always pass `--target`. With none, the script runs `Deploy`, which pushes an image and deploys to production (needs `GCLOUD_CREDENTIALS`).

Pushing to `master` runs `.github/workflows/build.yml`, which deploys automatically. Other branches run `ci.yml` (`Publish`).

## Notes for agents

- Run the tests with `dotnet test tests/server.Tests`. They use in-memory SQLite and need no database, network or secrets.
- Verify with `./build.sh --target Publish`, or `dotnet build src/server` for a quick check.
- Work on a branch and open a PR. `master` deploys on push.
- Local development uses the production database. Don't create, edit or delete data in the running app, and don't run migrations, unless the user explicitly asks.
- Design every change to be backward compatible with the latest `master` (see the database section above). Don't test it against the database. Keep it in mind while designing.
- Don't ask for connection strings or other secrets in chat. The user sets them with `dotnet user-secrets`.
- Never commit secrets.
- Format F# with `dotnet fantomas <path>`.
- The .NET version appears in `global.json`, `build.fsproj`, `src/server/server.fsproj`, `src/database/Migrations.csproj`, the `Dockerfile` and both CI workflows. Change them together.
- `PLAN-*.md` files in the root are working notes for in-progress features.
