# Roadmap

Last updated: 2026-11-03. App runs at http://localhost:8080 via `docker compose up -d --build`.

## Where things stand

| Milestone | Status | Notes |
|---|---|---|
| 1. Scaffold | Done | Solution, packages, SQL Server compose, Dockerfile |
| 2. Core | **Mostly done** | Base62, create, redirect work. **No xUnit tests yet.** |
| 3. Razor UI | Done | Create form, result + copy, recent links, 404/410/429 pages |
| 4. Tracking and stats | Not started | |
| 5. Hardening | Partly done | Validation, reserved aliases, rate limiting already in |
| 6. Integration tests | Not started | |
| 7. Azure + CI/CD | Not started | |
| 8. Polish | Not started | |

## Next up (suggested order for tomorrow)

### A. Finish milestone 2: unit tests (~1 hr)
- [ ] Delete the template `UnitTest1.cs` in both test projects.
- [ ] `Base62Tests`: encode/decode round trip, `0`, large values, invalid character throws.
- [ ] `UrlValidatorTests`: http/https accepted; `javascript:`, `data:`, `ftp:`, relative URLs, empty, >2048 chars rejected; own-host rejected; alias rules and reserved words.
- [ ] `LinkServiceTests` with a fake `ILinkRepository` and a fake `TimeProvider`:
  - generated code is `Base62(id + offset)`
  - custom alias is used as-is
  - duplicate alias returns an error
  - expiry date set correctly (and `null` for "never")
  - resolve returns Found / NotFound / Expired and only counts clicks when Found

### B. Milestone 4: click tracking and private stats (~2-3 hrs)
- [ ] `Clicks` table: `Id`, `LinkId` (FK, indexed), `ClickedAt`, `Referrer`, `UserAgent`, `IpHash`. Add an EF migration.
- [ ] Record clicks asynchronously: `Channel<ClickEvent>` + `BackgroundService`, so redirects don't wait on the insert. Keep `Links.ClickCount` updated (batched).
- [ ] Manage token: generate a random token on create, store only its hash (`Links.ManageTokenHash`), return it once.
- [ ] `/stats/{code}?token=...` page: total clicks, clicks per day, top referrers, a delete/deactivate button.
- [ ] `DELETE /api/links/{code}` requiring the token (header or query).
- [ ] After creating a link, show the private manage URL on the result card and save it in the recent-links list (localStorage).

### C. Milestone 5: hardening (~2 hrs)
- [ ] Default API expiry to 30 days to match the form (currently the API defaults to "never").
- [ ] Cache code -> URL lookups with `IMemoryCache` (short TTL; invalidate on delete).
- [ ] Nightly `BackgroundService` to purge expired links and old clicks.
- [ ] Health check endpoint (`/health`) that checks the DB.
- [ ] Structured logging (Serilog or NLog).
- [ ] Optional: Cloudflare Turnstile on the create form if bots show up.
- [ ] Review: the unique-violation exception is logged by EF as an error on duplicate alias; filter or downgrade that log.

### D. Milestone 6: integration tests (~2 hrs)
- [ ] `WebApplicationFactory<Program>` + Testcontainers `MsSql` fixture (Docker needed to run).
- [ ] Flow tests: create -> redirect (302, correct `Location`) -> stats; duplicate alias; expired -> 410; unknown -> 404; rate limit -> 429; invalid URL -> 400.
- [ ] Optional: Playwright test of the Razor form.

### E. Milestone 7: Azure + CI/CD (~3 hrs)
- [ ] Provision: resource group, App Service (Linux, B1 or F1), Azure SQL (serverless or free offer), Application Insights. Prefer a Bicep file in `infra/`.
- [ ] Connection string in App Service settings (or Key Vault).
- [ ] GitHub Actions: restore -> build -> unit tests -> integration tests -> publish -> deploy (`azure/webapps-deploy`) using OIDC, not stored secrets.
- [ ] Note in the README that serverless Azure SQL auto-pauses, so the first request after idle is slow.

### F. Milestone 8: polish (~1-2 hrs)
- [ ] README: architecture diagram, live demo link, screenshots (home, result, stats, Swagger).
- [ ] "Design decisions" section: 302 vs 301, async click tracking, Dapper on the hot path, anonymous + manage token instead of accounts, Base62 from the identity (sequential and guessable; mention the tradeoff).
- [ ] First git commit(s) and a remote repo.

## Known gaps / small things to remember
- Nothing is committed to git yet.
- Generated codes are sequential (`100001`, `100002`, ...), so links are enumerable. Fine for a demo; mention it, or shuffle the ID before encoding.
- No .NET SDK on the dev Mac; all `dotnet` commands ran through the `mcr.microsoft.com/dotnet/sdk:10.0` Docker image. `brew install --cask dotnet-sdk` would let you run `dotnet test` directly.
- A leftover failed .NET 9 scaffold sits in the Claude scratchpad; safe to ignore.
- Web project references `Microsoft.EntityFrameworkCore.Design` (private) only so `dotnet ef` works. Add migrations with:
  `dotnet ef migrations add <Name> -p src/UrlShortener.Infrastructure -s src/UrlShortener.Web -o Migrations`
