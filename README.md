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

## Status

See [ROADMAP.md](ROADMAP.md) for the detailed task list.

- [x] Milestone 1: solution scaffold, packages, SQL Server compose file
- [x] Milestone 2: core (Base62, create link, redirect), no unit tests yet
- [x] Milestone 3: Razor UI
- [ ] Milestone 4: click tracking and stats
- [ ] Milestone 5: hardening
- [ ] Milestone 6: integration tests
- [ ] Milestone 7: Azure + CI/CD
- [ ] Milestone 8: polish
