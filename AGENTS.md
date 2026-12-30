# AGENTS.md

Guide for coding agents working in this repository. Read `README.md` for setup, settings and build targets. This file covers architecture, conventions and the rules that keep production safe.

## Critical safety rules

- **Local development uses the production database.** There is no dev database. Don't create, edit or delete data in the running app, and don't run migrations, unless the user explicitly asks.
- **Starting the server applies migrations.** `configureApp` in `src/server/Program.fs` calls `dbContext.Database.Migrate()` on startup. Running `dotnet run` with a new, unmerged migration applies it to production. Don't start the server while a branch has a new migration unless the user asks for it. Read-only mode (below) skips migrations.
- **Run the server in read-only mode when you only need to look.** Use `dotnet run --project src/server --launch-profile server-readonly` (also `server-readonly` in `.claude/launch.json`), or set `ReadOnly=true`. `SaveChanges` then does nothing and returns 0, any other command that isn't a plain read throws, and migrations are skipped (`utils/ReadOnlyDatabase.fs`). The flag is off by default. It guards the app's `ApplicationDbContext`, and `utils/Email.fs` skips sending email. `dotnet ef`, direct SQL connections, Cloudinary uploads and Slack aren't covered. The mode is on if any configuration source sets `ReadOnly` to true. The `server-readonly` profile listens on http://localhost:5080, and the ordinary `server` profile on 5000. The server refuses command-line arguments, so `--ReadOnly=true` doesn't work.
- **`master` deploys on push** (`.github/workflows/build.yml` → Google Cloud Run). Work on a branch and open a PR.
- **Always pass `--target` to the build script.** With no target, `build.fs` runs `Deploy`.
- **Every change must be backward compatible with the latest `master`.** Production runs `master` against the same database as every branch. Prefer additive schema changes (new tables or columns). Don't rename or drop columns or tables, or tighten constraints, in the same release that stops using them.
- Don't ask for connection strings or secrets in chat. The user sets them with `dotnet user-secrets` in `src/server`. Never commit secrets.

## Architecture

A single-club team management site (wamkam.no). It's server-rendered HTML with islands of React that hydrate on the client.

```
src/
  database/   C# EF Core: ApplicationDbContext, Entities/, Migrations/ (Migrations.csproj)
  client/     F# shared + client code, compiled two ways:
                .NET (referenced by the server, for types and server-side rendering)
                Fable → JS (webpack, the browser bundle)
  server/     F# ASP.NET Core + Giraffe: routing, queries, persistence, HTML views
    client/   Legacy hand-written JS, LESS and fonts, bundled by src/server/webpack.config.js
    wwwroot/  Build output (wwwroot/compiled), served as static files
```

### Project references

`src/server/server.fsproj` references both `Migrations.csproj` and `src/client/src/client.fsproj`. The client project is therefore **shared code**. Types in the `Shared.*` namespaces (domain types, components, utilities) and the `Client.*` feature components compile into the server too, so a record defined in a client file is the API contract on both sides.

Code that only works in the browser must be guarded with `#if FABLE_COMPILER` (see `util/ReactHelpers.fs`, `util/Date.fs`, `components/client/*`).

### Request pipeline (server)

1. `Program.fs` registers EF Core (SQL Server), Identity with cookie auth and Facebook login, Giraffe, memory cache and Newtonsoft JSON (camelCase, option and union converters). It sets the culture to `nb-NO`.
2. `App.fs` defines the whole route table in a single `webApp` handler:
   - `Tenant.get ctx` resolves `(club, user)`. The club is currently hard-coded to `wamkam`. Both are cached in `MemoryCache`.
   - Users with an unconfirmed profile are redirected to `/spillere/endre/<user>`.
   - Routes are grouped with `subRoute` and guarded with `mustBeInRole [Role.Admin; Role.Trener; ...]` or `mustBeAuthenticated` (`common/Authorization.fs`).
   - `user => fun user -> ...` (`utils/GiraffeHelpers.fs`) unwraps an `Option<User>` and denies access when it's `None`.
3. Handlers return `HttpResult<'a>` (`utils/Results.fs`): `OkResult`, `Redirect`, `ValidationErrors`, `Unauthorized` or `NotFound`. Adapters in `common/Results.fs` turn them into responses:
   - `htmlGet` and `htmlPost` for pages (`htmlPost` binds a form into `Result<'a, string>`)
   - `jsonGet` (receives `Database`), `jsonGet2` (receives `HttpContext`) and `jsonPost` (deserializes the body) for APIs
   - Requests with the `json-mode: fable` header use Thoth/Fable JSON (`Json.fableSerialize` and `Json.fableDeserialize`). Everything else uses Newtonsoft.

### Feature layout (server)

Each feature lives in `src/server/features/<feature>/` and is usually split into:

| File | Purpose |
|---|---|
| `Types.fs` | Feature-specific records and unions |
| `Queries.fs` | Read-only `query { ... }` expressions against `ctx.Database` |
| `Persistence.fs` | Writes (`db.X.Add`, mutate, `db.SaveChanges()`) |
| `Api.fs` / `<Feature>Api.fs` | JSON endpoints returning `HttpResult` |
| `pages/*.fs` | Page handlers that build Giraffe ViewEngine HTML and wrap it in `layout club user (fun o -> { o with Title = ... }) ctx` |
| `Refresh.fs` | Scheduled scrapers (fotball.no via `FSharp.Data.HtmlProvider`) hit at `/api/.../refresh` |

Shared server code lives in `utils/` (generic helpers), `components/` (server-side HTML components) and `common/` (tenant, auth, layout, error views and notifications).

### Client islands (Fable)

Most pages are plain server-rendered Giraffe ViewEngine HTML. Interactive parts are React components written in F# under `src/client/src`, and a server page embeds them using one of the helpers in `src/server/utils/Client.fs`.

#### Isomorphic views (preferred)

Some views are **isomorphic**: the same F# component renders on the server and then hydrates in the browser. **Use this pattern for new interactive views.** The page arrives fully rendered (fast first paint, works before JS loads, crawlable), and there's one component instead of separate server and client markup.

How it works:

1. The server page calls `Client.isomorphicView containerId element model`. It renders the component to HTML with `Fable.ReactServer.renderToString`, and writes the model as Fable JSON into a global JS variable named after the container id.
2. The browser bundle includes the same component file, which calls `hydrateView containerId Decode.Auto.fromString<Model> element` at module level. React attaches to the existing markup instead of re-rendering it.

Because the component also runs on .NET during server rendering, it must render the same output on both sides from the model alone. Keep browser-only code (`window`, `document`, `localStorage`, fetching data on mount) out of the render path, or guard it with `#if FABLE_COMPILER`. Pass everything the first render needs in the model.

Examples: `src/client/src/features/players/PlayerStats.fs`, rendered with `Client.isomorphicView` in `src/server/features/players/pages/Show.fs`. `src/client/src/features/fines/RemedyRates.fs` is rendered with `isomorphicViewOld` in `src/server/features/fines/RemedyRates.fs`.

`isomorphicViewOld` is the same thing for older components with the `element props children` signature. Those hydrate with `hydrate` instead of `hydrateView`. Use `isomorphicView` for new code.

#### Other patterns (existing code)

- `Client.clientView id model` writes only the props and an empty container. The component mounts with `ReactHelpers.render` / `render2` in the browser, so nothing shows until JS loads. Many existing views use this (for example `GamePlan`, `ManagePlayers`, `EditGameEvents`). Don't add new ones, and consider converting a view to isomorphic when you make substantial changes to it.
- `Client.comp component model` renders a small component inline, with its props in a `data-props` attribute.

#### Adding a new isomorphic view

1. Create `src/client/src/features/<feature>/<Name>.fs` with a `containerId`, a model record, an `element: Model -> ReactElement` and a top-level `hydrateView containerId Decode.Auto.fromString<Model> element` call.
2. Add the file to `client.fsproj` in dependency order.
3. Reference the component in `src/client/src/App.fs` (`EntryPoint`) so Fable includes it in the bundle.
4. Render it from a server page with `Client.isomorphicView containerId element model`.

Client components are mostly class-style `komponent<Props, State>` (`util/ReactHelpers.fs`) with `setState`. Newer code also uses Feliz. HTTP calls go through `util/Http.fs`, which sends the `json-mode: fable` header.

### Database

- Entities are C# classes in `src/database/Entities`. Most inherit `Entity`, whose `Id` is a client-generated `Guid`.
- Data is scoped per club with a `ClubId` column. **Every query must filter by the current club.** Unwrap it with `let (ClubId clubId) = club.Id`. For child rows, check ownership through the parent (for example `fine.Rate.ClubId = clubId`), and return `NotFound` or `Unauthorized` when it doesn't match.
- `RemedyRates` is soft-deleted with `IsDeleted`. Filter on it explicitly; there are no global query filters. Other tables are hard-deleted.
- Migrations: `cd src/database && dotnet ef migrations add <PascalCaseName>`. Keep them additive (see the safety rules). Commit the generated `.cs`, `.Designer.cs` and the updated `ApplicationDbContextModelSnapshot.cs` together.

## Conventions

### Language and naming

- **User-facing text, routes and role names are Norwegian** (`/spillere/endre`, `/konto/innlogging`, `Role.Trener`, `Role.Botsjef`, `"Ingen tilgang"`). Keep new UI copy and URLs in Norwegian, matching the surrounding pages.
- Code identifiers, module names and comments are in English.
- Modules are named for their path, such as `Server.Features.Fines.Api`, `Client.Fines.RemedyRates` and `Shared.Domain.Members`.
- Wrap IDs in single-case unions (`ClubId`, `UserId`, `TeamId`) and unwrap them with pattern matching rather than passing raw `Guid`s or strings between layers.

### F# style

- F# compile order matters. When you add a file, insert it in the right place in `server.fsproj` or `client.fsproj`, after its dependencies.
- Pass dependencies explicitly. Handlers take `club`, `user`, `ctx` or `db` as parameters. There's no DI beyond `ctx.Database` and `ctx.GetService`.
- Prefer pipelines and `function` matches on `Seq.tryHead` results, as the existing code does.
- Use `Option`, not `null`. Use `!!` (`Strings.defaultValue`) to turn nullable strings from EF into non-null values.
- Useful operators: `&?` shows an element conditionally (client), and `=>` unwraps an option or user.
- Format F# with `dotnet fantomas <path>` (version pinned in `.config/dotnet-tools.json`). `.editorconfig` sets 4-space indentation and a 140-character line length. Format only the files you change, so diffs stay readable.

### Styles

- **Always use the color variables** in `src/server/client/stylesheets/constants/colours.less`. Never hardcode a color (hex, `rgb()`, `rgba()` or a name such as `white`) anywhere else. For shades and transparency, use a LESS function on a variable, such as `darken(@blueLight, 10)` or `fade(@black, 7)`.
- Use an existing variable if one fits. If none does, add a named one to `colours.less` and use that.
- The only exception to the color rules is the first part of `lib/datepicker.less`, which is copied from react-datepicker.
- **Use the size variables** in `src/server/client/stylesheets/constants/sizes.less` for all new styles. The number in each name is the size in pixels, and the value is in `rem`. The root font size is 10px, so `1rem` is 10px, not 16px.
  - **Spacing** (`margin`, `padding`, `gap`): use `@space-10`, `@space-20`, `@space-30` and so on. 10px and 20px are the normal choices. Use `@space-5` only for tight gaps. For negative values, write `-@space-10`.
  - **Space between siblings**: use a flex or grid container with `gap`, not a margin on each item. A margin also adds unwanted space after the last item. On elements with a clearfix, such as `.nav`, hide `:before` and `:after`, because they count as flex items and get a gap too.
  - **Font sizes**: use `@font-size-12` to `@font-size-30`. This is a fixed set. Pick the closest size, and don't add a new one unless the user asks for it.
- **Don't use `em` in new styles**, because it compounds when elements are nested. For other dimensions, such as widths and heights, use `rem`. `px` is fine for borders, border radius, shadows and media queries.
- Many existing styles still use `em` and hardcoded `px`. Don't copy them, and don't refactor them unless the user asks. When you change a spacing or font-size value in an existing rule, switch that value to a variable. An `em` value is relative to the element's font size, so work out its size in pixels first.

### Dependencies and versions

- .NET tools are pinned in `.config/dotnet-tools.json` (Fable, dotnet-ef, Fantomas, Femto). Run `dotnet tool restore` first.
- The .NET version appears in `global.json`, `build.fsproj`, `src/server/server.fsproj`, `src/database/Migrations.csproj`, the `Dockerfile` and both CI workflows. Change them together.
- `src/client/package.json` and `src/server/package.json` are separate npm projects. Install packages in the one that uses them.

## Running locally for testing

When the user wants to test in the browser, start all three watchers in the background, from the repository root. The site is on http://localhost:5080.

- Server: `dotnet watch --non-interactive --project src/server run --launch-profile server-readonly`. F# changes rebuild and restart it, in about 15 seconds.
- JS/CSS: `npm --prefix src/server run watch`
- Fable client: `npm --prefix src/client run watch`

Keep the `server-readonly` profile unless the user asks for writes. Stop the server watcher before running `dotnet build` or `dotnet test`, because the running server locks its output files. The watchers write development bundles to `wwwroot/compiled`.

## Verifying changes

The automated tests in `tests/server.Tests` cover read-only mode and some server behaviour. They use in-memory SQLite and need no database, network or secrets.

- Tests: `dotnet test tests/server.Tests`.
- Quick check: `dotnet build src/server`. This compiles the shared client code for .NET, too.
- Full check, the same as CI on branches: `./build.sh --target Publish` (`build.cmd` on Windows). This also runs the Fable and webpack builds, which catch Fable-only errors that `dotnet build` misses.
- `features/table/Refresh.fs` and `features/game/Refresh.fs` build their `HtmlProvider` types from the local `.html` samples in every configuration, so building needs no network access. The live pages are fetched when the refresh runs.
- Don't verify by writing data through the running app. It's the production database.

## Working notes

- `PLAN-*.md` files in the root are working notes for in-progress features. Read the relevant one before continuing that feature, and update it as the plan changes.
- Commit messages are short, imperative summaries (for example, "Fix refresh games" or "Support 3 games pr season").
