# Roadmap

Last updated: 2026-11-03. App runs at http://localhost:8080 via `docker compose up -d --build`.

## Where things stand

| Milestone | Status | Notes |
|---|---|---|
| 1. Scaffold | Done | Solution, packages, SQL Server compose, Dockerfile |
| 2. Core | Done | Base62, create, redirect, plus 73 xUnit tests (Base62, validation, LinkService) |
| 3. Razor UI | Done | Create form, result + copy, recent links, 404/410/429 pages, post/redirect/get |
| 4. Tracking and stats | Done | Clicks table, async recorder, manage token, /stats page, stats + delete API (86 unit tests) |
| 5. Hardening | Done | Validation, rate limits (create + redirect), 60s redirect cache, expiry cleanup job, /health, JSON logs, security headers + CSP, case-sensitive codes (93 unit tests) |
| 6. Integration tests | Done | 44 tests: API, pages, stats/manage, health, headers, rate limit; real SQL Server via Testcontainers |
| 7. Azure + CI/CD | Written, **not yet deployed** | Bicep, GitHub Actions (CI + OIDC deploy), App Insights, persistent keys; needs your Azure subscription to provision (docs/DEPLOYMENT.md) |
| 8. Polish | Done (except live demo link) | README with diagram, screenshots and design decisions; Swagger docs; UI nits fixed |

## Next up (suggested order)

### A. Milestone 2 unit tests: DONE (73 tests in tests/UrlShortener.UnitTests)

### B. Milestone 4: click tracking and private stats: DONE
- `Clicks` table, `Channel`-based queue + `ClickRecorder` background service (batched inserts, drains on shutdown).
- Manage token: random, only the SHA-256 hash is stored, shown once after creation (TempData) and saved in the browser's recent links.
- `/stats/{code}?token=...` page (totals, 30-day chart, top referrers, deactivate); `GET /api/links/{code}/stats` and `DELETE /api/links/{code}` with the `X-Manage-Token` header. A wrong token returns 404, same as a missing link.
- Privacy: only the referrer host is stored, the IP is salted+hashed (`Clicks:IpHashSalt`, **override in production**).

### C. Milestone 5: hardening: DONE
- API links default to a 30-day expiry (`expiryDays: 0` = never).
- `CachingLinkRepository` caches redirect lookups for 60s (misses aren't cached; deactivate evicts on the same instance).
- `ExpiredLinkCleaner` deletes links expired for more than 7 days (clicks cascade), first run 1 min after start, then every 6 h.
- `/health` checks DB connectivity.
- JSON console logging outside Development; EF's duplicate-key error log silenced (handled in code).
- Security headers on every response; strict CSP everywhere except `/swagger`. The one inline `onsubmit` was moved into site.js.
- Redirects get their own, looser rate limit (300/min per IP).
- **Bug fixed:** `Links.Code` now uses a case-sensitive collation. Before, generated codes that differ only by case (e.g. `…A` / `…a`, from about the 46th link) would have collided on the unique index.
- Not done: Serilog/Application Insights wiring (do it in milestone 7 with the Azure resources), Turnstile CAPTCHA (only if bots show up).

### D. Milestone 6: integration tests: DONE
- `WebApplicationFactory<Program>` + a shared Testcontainers SQL Server (`tests/UrlShortener.IntegrationTests`).
- Covers create/redirect/expiry/aliases, async click stats, manage-token auth, deactivate (incl. cache eviction), form flow with antiforgery and post/redirect/get, error pages, health, security headers, and rate limiting (429).
- Includes a regression test for the case-sensitive code collation (75 generated links).
- Config (connection string, `RateLimits:CreatePerMinute`/`RedirectPerMinute`) is now read from the built host so tests can override it.
- Not done: Playwright browser test of the form (optional); a CI workflow that runs these (milestone 7).

### E. Milestone 7: Azure + CI/CD: WRITTEN, waiting for you to provision
- [x] `infra/main.bicep` (+ `main.bicepparam`): App Service (Linux, .NET 10), serverless Azure SQL, Application Insights + Log Analytics. Compiles with `az bicep build`.
- [x] `.github/workflows/ci.yml`: build, unit + integration tests (Testcontainers on the runner), Docker build, Bicep validation, then OIDC deploy and a `/health` smoke test. The deploy job is skipped until `AZURE_WEBAPP_NAME` is set. Passes `actionlint`.
- [x] App: Azure Monitor/Application Insights when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set; data-protection keys persisted via `DataProtection:KeysPath` (verified: keys survive a restart in a Production-mode container).
- [x] `docs/DEPLOYMENT.md`: provisioning, OIDC federated credential, GitHub variables, operating notes.
- [x] `.github/dependabot.yml` for NuGet, Actions and Docker.
- [ ] **You:** run the steps in `docs/DEPLOYMENT.md` (needs `az login`), then check the first workflow run.
- [ ] After the first deploy: watch Application Insights for errors, and confirm the live URL works end to end.
- [ ] Optional: switch SQL auth to a managed identity; custom short domain.

### F. Milestone 8: polish: DONE (live demo link pending the Azure deployment)
- [x] README: overview, screenshots (captured with headless Chromium and reviewed: light, dark, mobile, errors, Swagger), Mermaid architecture diagram (renders), design decisions, API reference, configuration table, test and deploy instructions.
- [x] UI fixes found while reviewing screenshots: referrer count alignment, Deactivate button spacing, copy button now falls back to `execCommand` on plain HTTP.
- [x] Swagger: proper title/description, endpoint summaries and documented responses.
- [x] Git history pushed to GitHub with CI badge.
- [ ] Add the live demo URL (and a live screenshot) to the README after the first Azure deployment.
- [ ] Optional: make the repository public once you're happy with it (it is private now).

## Ideas if you keep going

- QR code for each short link; link editing; a "my links" view backed by the manage token.
- Click deduplication / bot filtering and a country breakdown (GeoIP).
- Microsoft Entra (managed identity) authentication to Azure SQL instead of a password.
- Playwright end-to-end test of the form and stats page in CI.
- Output caching or a CDN in front of the redirect for very high traffic; Redis if you scale beyond one instance.

## Known gaps / small things to remember
- Set a real `Clicks__IpHashSalt` (App Service setting) before deploying; the dev default is in appsettings.json.
- Data-protection keys are persisted to `/home` on App Service (single instance). With more than one instance they'd need shared storage (blob storage / Key Vault) or the one-time manage link and form tokens can fail across instances.
- The manage token travels in the URL query string for the stats page, so it can appear in browser history and server logs; fine for a demo, mention in the README.
- Public `GET /api/links/{code}` exposes the click count to anyone who knows the code.
- Deactivated links keep their alias reserved.
- The redirect cache is per instance: with several instances a deactivated link can keep redirecting for up to 60s on the others.
- CSP and the stats page were checked with curl only (headers present, page returns 200); eyeball them once in a browser.
- Nothing is committed to git yet.
- Generated codes are sequential (`100001`, `100002`, ...), so links are enumerable. Fine for a demo; mention it, or shuffle the ID before encoding.
- No .NET SDK on the dev Mac; all `dotnet` commands ran through the `mcr.microsoft.com/dotnet/sdk:10.0` Docker image. `brew install --cask dotnet-sdk` would let you run `dotnet test` directly.
- A leftover failed .NET 9 scaffold sits in the Claude scratchpad; safe to ignore.
- Web project references `Microsoft.EntityFrameworkCore.Design` (private) only so `dotnet ef` works. Add migrations with:
  `dotnet ef migrations add <Name> -p src/UrlShortener.Infrastructure -s src/UrlShortener.Web -o Migrations`
