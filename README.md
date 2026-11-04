# URL Shortener

ASP.NET Core (.NET 10) + Razor Pages + EF Core / Dapper + SQL Server, deployed to Azure.
Anonymous by design: creators get a private manage link instead of an account.

## Layout

```
src/
  UrlShortener.Web/            Razor Pages + API endpoints, Swagger, middleware
  UrlShortener.Core/           entities, Base62 generator, services, interfaces
  UrlShortener.Infrastructure/ EF Core DbContext/migrations, Dapper redirect lookup
tests/
  UrlShortener.UnitTests/          xUnit
  UrlShortener.IntegrationTests/   WebApplicationFactory + Testcontainers SQL Server
```

## Local development

```bash
docker compose up -d --build   # SQL Server on :1433, app on http://localhost:8080
```

Open http://localhost:8080 for the UI and http://localhost:8080/swagger for the API docs.
Migrations are applied automatically on startup.

With the .NET 10 SDK installed you can also run `docker compose up -d sqlserver` and then
`dotnet run --project src/UrlShortener.Web`.

## Tests

- **Unit tests** (`tests/UrlShortener.UnitTests`): no dependencies.
- **Integration tests** (`tests/UrlShortener.IntegrationTests`): boot the real app with `WebApplicationFactory` against a
  throwaway SQL Server started by Testcontainers, so Docker must be running.

With the .NET 10 SDK installed: `dotnet test`. Without it, run the SDK in Docker (Docker Desktop on macOS):

```bash
docker run --rm -v "$PWD":/work -w /work \
  -v /var/run/docker.sock:/var/run/docker.sock --group-add 0 \
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal -e TESTCONTAINERS_RYUK_DISABLED=true \
  -e HOME=/tmp mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

## Deploying

Infrastructure is defined in `infra/main.bicep` and the pipeline in `.github/workflows/ci.yml`.
See [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) for the step-by-step Azure setup.

## Status

See [ROADMAP.md](ROADMAP.md) for the detailed task list.

- [x] Milestone 1: solution scaffold, packages, SQL Server compose file
- [x] Milestone 2: core (Base62, create link, redirect) with unit tests
- [x] Milestone 3: Razor UI
- [x] Milestone 4: click tracking and stats
- [x] Milestone 5: hardening
- [x] Milestone 6: integration tests
- [~] Milestone 7: Azure + CI/CD (written, not yet provisioned)
- [ ] Milestone 8: polish
