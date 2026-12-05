# APCS Backend

APCS (AI-Powered POD Content Studio) is a graduation-project backend for creating and managing Print-on-Demand content. The backend is an ASP.NET Core 8 Web API organized with Clean Architecture, feature services backed by a generic repository, database-first Entity Framework Core, PostgreSQL (pgvector) self-hosted with Docker, custom JWT authentication, and Redis caching.

## Current capabilities

- Register, email verification, login, refresh-token rotation, logout, and current-user endpoints.
- Direct EF account storage with GUID user identifiers and ASP.NET Core password hashing.
- Hashed refresh-token storage, revocation, and optimistic concurrency handling.
- Feature services (`I{Feature}Service`) backed by `IRepository<T>` and focused repositories, with FluentValidation invoked directly by each service method.
- Global exception handling and `ProblemDetails` responses.
- Fifty database-first EF Core entities reverse-engineered from schema `public`.
- Redis-backed `ICacheService`, Swagger/OpenAPI, CORS, and a health endpoint.
- Five MSTest unit-test projects with a behavioral coverage gate in CI.

The business data model is broader than the implemented use cases. Most non-authentication features do not yet have an Application service or API endpoints. `EmailService` is currently a development logging adapter, and the repository does not yet contain integration-test infrastructure for PostgreSQL writes, Redis, authorization, or the complete HTTP pipeline.

## Repository map

| Path | Responsibility |
|---|---|
| `API/` | ASP.NET Core host, controllers, HTTP contracts, middleware, authentication, and response mapping |
| `Application/` | Feature-oriented commands, queries, handlers, validators, responses, and external abstractions |
| `Domain/` | Generated database POCOs, custom partial behavior, value objects, enums, and domain exceptions |
| `Infrastructure/` | Generated EF context, PostgreSQL account persistence, JWT, Redis, email, and other adapters |
| `Common/` | Shared result/error primitives, constants, helpers, and general extensions |
| `tests/` | Unit tests mirroring the production assemblies |
| `.agent/` | APCS-specific AI prompts, workflows, and skills; not a policy source |

Read [Architecture](docs/ARCHITECTURE.md) before changing layer boundaries or adding a use case. See [Contributing](CONTRIBUTING.md) for the development workflow and [Testing](docs/TESTING.md) for test placement.

## Prerequisites

- .NET 8 SDK. The exact patch version is pinned by [`global.json`](global.json); install that version or a later patch.
- PostgreSQL reachable through `ConnectionStrings__DefaultConnection`.
- Redis. The repository's Docker Compose file runs Redis 7 locally.
- Docker Desktop or another container runtime if using the provided Redis service.

## Local setup

From the solution root:

```powershell
Copy-Item .env.example .env
docker compose up -d redis
dotnet tool restore
dotnet restore Capstone.sln
```

Edit `.env` with a reachable PostgreSQL connection and a development-only JWT signing key. `.env` is ignored by Git; never commit it.

Schema changes are Flyway migrations in [`migrations/`](migrations/README.md); the API never applies them itself. After a migration reaches the dev database, regenerate only the checked-in database model:

```powershell
./scripts/Scaffold-Database.ps1
```

Start the API:

```powershell
dotnet run --project API
```

The development profiles use `https://localhost:7148` and `http://localhost:5191`. Swagger is available at `/swagger` in Development, and the health endpoint is `/health`.

## Instagram Business Login

Instagram connection is a per-user OAuth flow. Configure the API environment with the Meta app values below; keep `Instagram__AppSecret` in the environment only and never in source control or browser code:

```text
Instagram__AppId=2398460124026208
Instagram__AppSecret=<secret from Meta App settings>
Instagram__ConfigId=3327641254102078
Instagram__RedirectUri=https://podivo.io.vn/api/integrations/instagram/oauth/callback
Instagram__GraphVersion=v27.0
Instagram__RequiredPermissions=instagram_basic,instagram_content_publish,pages_show_list,pages_read_engagement,business_management
Instagram__OAuthReturnPagePath=/instagram/callback
```

The redirect URI must be registered in the Meta app's Facebook Login for Business configuration. In the FE, open **API keys → Connect Instagram**. The signed-in user authorizes Meta, and the API stores the encrypted token against that user; no token is entered or returned by the FE. The user must authorize a Professional Instagram account linked to a Facebook Page. If Meta returns multiple eligible accounts, the API exposes a short-lived account-selection step at `/api/integrations/instagram/oauth/pending/{selectionId}` and `/api/integrations/instagram/oauth/select/{selectionId}`.

Manual smoke test: run the migration, start the API and FE, connect from the API keys screen, complete Meta authorization, verify the account appears in the list, then disconnect and connect again. Test an expired/reused callback state and a revoked Meta token; both must require reconnecting and must not reveal a token, authorization code, app secret, or raw Graph error.

## Verification

Run the fast test suite:

```powershell
dotnet test Capstone.sln
```

Run the same Release build, coverage collection, and quality gate used by CI:

```powershell
./scripts/Test-WithCoverage.ps1
```

Coverage reports are generated under the ignored `artifacts/coverage` directory.

## Documentation

- [Architecture and Service/Repository rules](docs/ARCHITECTURE.md)
- [Contributing and adding a feature](CONTRIBUTING.md)
- [Testing strategy](docs/TESTING.md)
- [AI-agent instructions](AGENTS.md)
- [AI-tooling catalog](.agent/README.md)
