# ADR 0002: Feature services, repository pattern, and one-way layer dependencies

- Status: Accepted (documented 2026-12-21; retrospective record of the initial setup decision)
- Deciders: project team
- Context area: `API`, `Application`, `Infrastructure`, `Domain`, `Common`; canonical rules in [`docs/ARCHITECTURE.md`](../ARCHITECTURE.md)

## Context

The API serves several bounded areas (auth, workflows, RAG/assistant,
billing-adjacent callbacks) against one PostgreSQL database. Early on, the
team needed rules that keep HTTP concerns out of business logic, keep the
Domain free of framework types, and make every use case testable without
booting the web host.

## Decision

1. **One-way dependencies.** `API → Application, Infrastructure, Common`;
   `Infrastructure → Application, Domain, Common`; `Application → Domain,
   Common`; `Domain` references nothing above it. API is the composition
   root and owns only the HTTP pipeline.
2. **Feature services own use cases.** Each feature exposes an
   `I{Feature}Service` in Application, backed by a generic `IRepository<T>`
   plus focused repositories where queries stop being generic. Services
   authorize, validate (FluentValidation invoked by the guarding method),
   coordinate Domain behaviour, and return `Result`/`Result<T>`.
3. **Infrastructure implements Application abstractions** (persistence,
   JWT, cache, AI providers) and translates provider failures behind those
   abstractions instead of leaking SDK exceptions upward. Domain entities
   from the database-first scaffold stay persistence-shaped; custom
   behaviour lives in partials outside the generated folders.
4. **No technology by habit.** A dependency is added only for an approved
   feature; its durable architectural consequence is documented
   (e.g. ADR 0001 for the RAG caches).

## Consequences

- Use cases are unit-testable with mocked repositories (MSTest +
  FluentAssertions + Moq) without HTTP or a database.
- Layer violations are caught by ordinary project references at build time.
- Contributors must place new types by the rules in `docs/ARCHITECTURE.md`
  (task table in `AGENTS.md`), which is the single source of truth when this
  ADR and the code disagree.

## Alternatives considered

- Logic in controllers: rejected — untestable without the host and couples
  HTTP models to business rules.
- Adding a generic Clean Architecture/CQRS framework wholesale: rejected —
  the architecture doc forbids adopting technology merely because generic
  guidance recommends it; the service+repository shape covers our use cases.
- Microservices per feature: rejected — one modular monolith matches the
  team's size and the shared PostgreSQL/Redis infrastructure.
