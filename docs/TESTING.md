# APCS Backend Testing

This document is the source of truth for test boundaries, placement, conventions, and verification commands.

## Current test layout

The unit-test projects mirror production assemblies:

| Project | Primary scope |
|---|---|
| `APCS.Common.UnitTests` | Result/error primitives, helpers, extensions, and wrappers |
| `APCS.Domain.UnitTests` | Value objects and domain behavior |
| `APCS.Application.UnitTests` | Feature services, validators, expected outcomes, and side effects |
| `APCS.Infrastructure.UnitTests` | Isolated adapters, options validation, and service registration behavior |
| `APCS.Api.UnitTests` | Controllers, result mapping, cookies, and exception middleware in isolation |

The projects use MSTest, FluentAssertions, and Moq. Tests that need a controllable clock use `FakeTimeProvider`.

## Unit versus integration tests

Use unit tests when behavior can be verified without a real external system:

- Domain invariants, transitions, and value objects.
- Application service decisions, repository/service calls, expected failures, and cancellation propagation.
- Validators, invoked directly or through the feature service method that calls them.
- Serialization-independent adapter behavior with a stable abstraction.
- Controller request mapping, result mapping, cookies, and other isolated HTTP behavior.

Use integration tests when correctness depends on framework/provider behavior:

- PostgreSQL query translation, constraints, indexes, reverse-engineered mappings, or transactions.
- EF Core tracking, concurrency, query filters, and relationships.
- Redis expiration, serialization interoperability, connectivity, or invalidation behavior.
- Dependency injection across the full host.
- Authentication, authorization, middleware ordering, routing, and complete HTTP request/response behavior.

The opt-in APCS.Infrastructure.IntegrationTests project verifies API-key ownership, soft-delete filtering and safe projection against PostgreSQL using a session-local temporary table and rollback. It is run separately from the unit-test solution with APCS_TEST_CONNECTION_STRING configured. No public table rows are changed. Do not label mock-based tests as integration coverage; use isolated real services for provider-dependent behavior.

`ReplicaRoutingTests` uses session-local tables in an isolated PostgreSQL test database
to simulate a stale replica, verify tracked account/workflow updates, and check
primary routing during transactions and after writes. The shared dev DDL guard also
blocks temporary-table DDL for personal dev logins, so do not point these fixtures at
shared dev or bypass the guard. Its read-pool protection test uses an UPDATE matching
no rows to verify primary fallback sessions reject writes. Run it with
`dotnet test tests/APCS.Infrastructure.IntegrationTests -- --filter FullyQualifiedName~ReplicaRoutingTests`.

## Test conventions

- Mirror the production namespace and folder beneath the corresponding test project.
- Name tests `Method_Scenario_ExpectedResult`, such as `Handle_WhenEmailExists_ReturnsConflict`.
- Keep Arrange, Act, and Assert conceptually distinct; comments are optional when the phases are already clear.
- Test public behavior rather than private methods or implementation details.
- Cover success, expected failure, boundary values, state transitions, and forbidden side effects.
- Verify that the original `CancellationToken` reaches asynchronous dependencies when relevant.
- Use deterministic clocks and data. Do not depend on the machine clock, network, file system, PostgreSQL, or Redis in a unit test.
- A bug fix requires a regression test that fails for the original behavior.
- Do not add tests for trivial getters, navigation properties, or data-only constructors solely to increase coverage.

## EF Core test boundary

Do not mock `DbSet` and do not use EF Core InMemory as a substitute for PostgreSQL. Both approaches can hide translation, constraint, transaction, and provider differences.

For an Application unit test, mock the focused repository, `IUnitOfWork`, or another Application abstraction. For a query whose behavior depends on actual EF translation, add a PostgreSQL integration test when that infrastructure exists.

## Adding tests for a feature

1. Identify the behavior and the layer that owns it.
2. Add tests to the mirrored test project and namespace.
3. Cover the successful path, each meaningful expected failure, boundary inputs, state changes, and absence of forbidden calls.
4. Test validators separately when their rule matrix is non-trivial.
5. Add provider or HTTP integration coverage when mocks cannot prove the behavior.
6. If a new behavioral namespace or Domain type is added, include it in the behavioral class filter in [`../scripts/Test-WithCoverage.ps1`](../scripts/Test-WithCoverage.ps1).
7. Run the focused test project, then the solution suite.

## Commands and coverage

Run all current tests:

```powershell
dotnet test Capstone.sln
```

Run one test project while iterating:

```powershell
dotnet test tests/APCS.Application.UnitTests/APCS.Application.UnitTests.csproj
```

Run the Release build, full coverage report, and behavioral gate used by CI:

```powershell
./scripts/Test-WithCoverage.ps1
```

The coverage command runs the five unit-test projects only. PostgreSQL/Redis integration tests run in the separate
CI integration job, which provisions their services before executing `dotnet test Capstone.sln`.

The behavioral gate requires at least 80% line coverage and 70% branch coverage. `scripts/Test-WithCoverage.ps1` and `.github/workflows/backend-ci.yml` enforce the gate; this document explains how to work with it.

Generated reports belong under `artifacts/coverage` and are not committed.

## Where to go next

- Deliver the production change these tests cover through *Adding a new feature* in [`../CONTRIBUTING.md`](../CONTRIBUTING.md).
- Confirm which layer owns the behavior in [`ARCHITECTURE.md`](ARCHITECTURE.md).
- Close out the change with the checklist in [`../.github/pull_request_template.md`](../.github/pull_request_template.md).
