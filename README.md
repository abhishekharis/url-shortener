# Shorty: a URL shortener

[![CI](https://github.com/abhishekharis/url-shortener/actions/workflows/ci.yml/badge.svg)](https://github.com/abhishekharis/url-shortener/actions/workflows/ci.yml)

A small, production-minded URL shortener built with **C#, ASP.NET Core (.NET 10), Razor Pages, EF Core, Dapper and
SQL Server**, with Bicep infrastructure and a GitHub Actions pipeline for Azure.

It is **anonymous by design**: nobody signs up. Creating a link returns a secret *manage link* that is the only way to see
that link's stats or deactivate it.

<p align="center">
  <img src="docs/images/result.png" alt="Creating a short link" width="46%">
  &nbsp;
  <img src="docs/images/stats.png" alt="Private stats page" width="46%">
</p>

## Features

- Shorten any `http(s)` URL, optionally with a **custom alias** and an **expiry** (1 day, 7 days, 30 days, never)
- Fast `302` redirects with an in-memory cache in front of the database
- **Click analytics**: total clicks, a 30-day chart and top referrers on a private stats page
- **No accounts**: a random manage token (shown once, stored only as a hash) controls stats and deactivation
- REST API with **OpenAPI/Swagger** docs
- Abuse protection: URL scheme allow-list, reserved aliases, rate limiting, security headers and a strict CSP
- Privacy-friendly analytics: only the referrer *host* and a *salted hash* of the IP are stored
- Responsive UI with automatic dark mode and visible keyboard focus states

<details>
<summary>More screenshots</summary>

| | |
|---|---|
| Recent links (kept in the browser) | Validation error |
| <img src="docs/images/recent.png" width="400"> | <img src="docs/images/error.png" width="400"> |
| Stats in dark mode | Mobile |
| <img src="docs/images/stats-dark.png" width="400"> | <img src="docs/images/mobile-result.png" width="200"> |
| Friendly 404 | API docs (Swagger) |
| <img src="docs/images/not-found.png" width="400"> | <img src="docs/images/swagger.png" width="200"> |

The stats screenshots use demo data seeded into a local database (30 days of synthetic click history), not real traffic.

</details>

## How it works

```mermaid
flowchart LR
    user([Browser])

    subgraph app["ASP.NET Core app (one deployable)"]
        direction TB
        pages["Razor Pages<br/>create form and stats"]
        api["Minimal API<br/>/api/links"]
        redirect["Redirect endpoint<br/>/{code}"]
        cache[("Memory cache<br/>60 s")]
        queue[["Click queue<br/>(Channel)"]]
        recorder["ClickRecorder<br/>background batches"]
        cleaner["ExpiredLinkCleaner<br/>every 6 h"]
    end

    db[("SQL Server<br/>Links, Clicks")]

    user --> pages
    user --> api
    user -->|"GET /abc123"| redirect
    pages --> db
    api --> db
    redirect --> cache
    cache -->|"miss: Dapper"| db
    redirect -->|"enqueue, never blocks"| queue
    queue --> recorder
    recorder -->|"batched inserts"| db
    cleaner -->|"delete old expired links"| db
```

**A redirect**, step by step:

1. `GET /abc123` looks the code up in the memory cache and, on a miss, runs a single indexed Dapper query.
2. Missing or deactivated links return `404`, expired ones `410`, both rendered as friendly pages.
3. Otherwise the click is put on an in-memory queue (it never waits for the database) and the user gets a `302`.
4. A background service drains the queue and writes clicks in small batches.

### Project layout

```
src/
  UrlShortener.Core/            domain: Link, Base62, URL validation, LinkService, manage tokens (no dependencies)
  UrlShortener.Infrastructure/  EF Core DbContext + migrations, Dapper redirect lookup, caching decorator
  UrlShortener.Web/             Razor Pages, minimal API, middleware, background services
tests/
  UrlShortener.UnitTests/          93 tests, fakes only
  UrlShortener.IntegrationTests/   44 tests against a real SQL Server (Testcontainers)
infra/                          Bicep: App Service, Azure SQL, Application Insights
.github/workflows/ci.yml        build, test, validate, deploy
```

`Core` depends on nothing; `Infrastructure` and `Web` depend on it, so the business rules can be tested without a
database or a web server.

## Design decisions

**302, not 301.** A `301` is cached by browsers, so later clicks would never reach the server and could not be counted
(or deactivated). Correctness of the stats and of "deactivate" matters more than saving a request.

**Anonymous ownership with a manage token.** Instead of accounts, each link gets a 24-byte random token. Only its
SHA-256 hash is stored, comparison is constant-time, and a wrong token returns `404` exactly like a missing link, so
tokens can't be used to probe which codes exist. The trade-off: lose the manage link and you lose control of the link.

**Short codes come from the database identity.** The row is inserted, then its code is `Base62(id + 62^5)`. That
guarantees uniqueness with no collision retries and keeps codes at 6+ characters. The cost is that codes are sequential
and therefore guessable; that is fine for public links but worth knowing.

**Case-sensitive collation (a bug the tests caught).** Base62 codes are case-sensitive (`…A` and `…a` differ), but SQL
Server's default collation is not, so around the 46th link the unique index would have rejected a generated code. The
`Code` column now uses `Latin1_General_100_CS_AS`, and an integration test creates 75 links to guard it. This kind of
bug is invisible with an in-memory or SQLite test database, which is why the integration tests run on real SQL Server.

**EF Core for writes, Dapper for the hot path.** EF handles migrations, change tracking and the stats queries. The
redirect, which runs on every click, is a single hand-written query with no tracking overhead.

**Clicks are recorded asynchronously.** The redirect only enqueues an event onto a bounded `Channel`; a hosted
service batches inserts. Redirect latency doesn't include a database write. Trade-off: a crash can lose the last few
hundred milliseconds of clicks, and a full queue drops clicks rather than slowing users down. For analytics that is
the right side of the trade.

**A 60-second cache decorator.** `CachingLinkRepository` wraps the repository so the cache can be tested and swapped
without touching business logic. Misses are not cached (a link created a moment ago must work immediately) and
deactivating evicts the entry. With several instances a deactivated link could keep redirecting for up to 60 s on the
others.

**Privacy by default.** Only the referrer host is stored (not the full URL, which may contain tokens), the IP is stored
only as a salted hash, and the stats page sends `Referrer-Policy: no-referrer` so its secret URL can't leak.

**Defence in depth for a public endpoint.** Only `http(s)` URLs are accepted (no `javascript:` or `data:`), links
back to the service are rejected, reserved aliases are blocked, creation is rate limited per client, and every
response carries `nosniff`, `X-Frame-Options` and a strict Content-Security-Policy.

## API

Interactive docs are served at `/swagger`.

| Method | Path | Description |
|---|---|---|
| `POST` | `/api/links` | Create a link. Returns the short URL plus a one-time `manageToken` |
| `GET` | `/api/links/{code}` | Public details and click count |
| `GET` | `/api/links/{code}/stats` | Daily clicks and top referrers (needs `X-Manage-Token`) |
| `DELETE` | `/api/links/{code}` | Deactivate the link (needs `X-Manage-Token`) |
| `GET` | `/{code}` | The redirect: `302`, or `404` / `410` |
| `GET` | `/health` | Health check (database connectivity) |

```bash
# create (omit expiryDays for 30 days, send 0 for "never")
curl -s -X POST http://localhost:8080/api/links \
  -H 'Content-Type: application/json' \
  -d '{"url": "https://example.com/some/long/path", "alias": "my-link", "expiryDays": 7}'

# stats, using the manageToken from the response above
curl -s http://localhost:8080/api/links/my-link/stats -H 'X-Manage-Token: <manageToken>'
```

## Run it locally

You need Docker. (The .NET SDK is optional.)

```bash
docker compose up -d --build   # SQL Server on :1433 and the app on http://localhost:8080
```

Open <http://localhost:8080>. Migrations are applied automatically on startup. With the .NET 10 SDK you can also run
`docker compose up -d sqlserver` and `dotnet run --project src/UrlShortener.Web`.

### Configuration

| Setting | Default | Purpose |
|---|---|---|
| `ConnectionStrings:Default` | local SQL Server | Database connection |
| `Clicks:IpHashSalt` | dev value | Salt for hashing client IPs. **Set a real secret in production** |
| `RateLimits:CreatePerMinute` | `10` | Link creations per client per minute |
| `RateLimits:RedirectPerMinute` | `300` | Redirects per client per minute |
| `DataProtection:KeysPath` | unset | Persist antiforgery/TempData keys (set on App Service) |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | unset | Enables Azure Monitor telemetry |

## Tests

- **Unit tests** (93): Base62, URL and alias validation, link creation and expiry, manage tokens, authorization, stats
  zero-fill, the cache decorator and the expiry purge, all against fakes.
- **Integration tests** (44): the real app on a throwaway SQL Server started by Testcontainers. They cover create,
  redirect, expiry, aliases, asynchronous click stats, token authorization, deactivation (including a warm cache), the
  form flow with antiforgery, error pages, health, security headers and rate limiting.

With the .NET 10 SDK: `dotnet test` (Docker must be running). Without it, use the SDK image:

```bash
docker run --rm -v "$PWD":/work -w /work \
  -v /var/run/docker.sock:/var/run/docker.sock --group-add 0 \
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal -e TESTCONTAINERS_RYUK_DISABLED=true \
  -e HOME=/tmp mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

## Deploying to Azure

[`infra/main.bicep`](infra/main.bicep) defines an App Service (Linux, .NET 10), a serverless Azure SQL database and
Application Insights. [`ci.yml`](.github/workflows/ci.yml) builds, tests, validates the Dockerfile and Bicep, and
deploys on every push to `main` using passwordless OIDC sign-in. Step-by-step setup is in
[docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

> **Status:** the infrastructure and pipeline are written and validated (Bicep compiles, the workflow runs green with
> the deploy job skipped), but I have not yet provisioned it in an Azure subscription, so there is no live demo URL.

## Known limitations

- The manage token appears in the stats URL, so it can end up in browser history or server logs.
- The redirect cache and data-protection keys are per instance; the app is designed for one instance as deployed.
- Short codes are sequential, hence guessable.
- Clicks are buffered in memory, so a crash can lose the last moments of data.
- The database login is a SQL password in an app setting (a managed identity would be better).

See [ROADMAP.md](ROADMAP.md) for the full list and what could come next.
