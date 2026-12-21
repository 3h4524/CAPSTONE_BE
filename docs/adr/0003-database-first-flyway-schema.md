# ADR 0003: Database-first schema managed by Flyway migrations, EF models generated

- Status: Accepted (documented 2026-12-21; retrospective record of the initial setup decision)
- Deciders: project team
- Context area: `migrations/`, `Domain/Entities/Generated`, `Infrastructure/Persistence/Generated`, workflow in `AGENTS.md`

## Context

All developers share one dev PostgreSQL database, and production runs the
same schema. If the schema drifts between environments — or is edited by
hand on one machine — bugs appear only in production and rollbacks become
guesswork. EF Core models also had to match the real schema exactly,
including pgvector columns for RAG.

## Decision

1. **SQL migrations are the source of truth.** Schema changes are written as
   Flyway migrations `migrations/V<yyyyMMddHHmm>__<what_it_does>.sql`,
   created with `scripts/New-Migration.ps1` and applied to the dev database
   with `scripts/Migrate-DevDb.ps1 -Scaffold` (Flyway switches to the
   migrator role; hand-written DDL from app logins is refused by the DB).
2. **EF models are generated, never hand-edited.** The scaffold regenerates
   `Domain/Entities/Generated` and `Infrastructure/Persistence/Generated`
   from the migrated schema. Custom behaviour goes in partial files outside
   those folders.
3. **No EF Core migrations / `dotnet ef database update`.** They would let
   the schema evolve independently of what Flyway has applied, breaking
   checksum history on the shared database.
4. Migration + regenerated files are committed together with the code that
   uses them; an already-applied migration file is never edited (write a new
   one, or `repair` only for checksum accidents per `AGENTS.md`).

## Consequences

- Every environment converges to the same schema by replaying `migrations/`;
  `flyway_schema_history` makes drift and half-applied changes detectable.
- Generated-model churn is deliberate noise: reviewers can see schema and
  model change in one commit.
- Local setup is one extra step (run migrations before the API), documented
  in `AGENTS.md` § Local environment; integration tests still provision
  their own schema with `EnsureCreated`.

## Alternatives considered

- EF code-first migrations: rejected — the deployed/shared schema would no
  longer be the source of truth, and the dev-DB migrator guard exists
  precisely to refuse out-of-band DDL.
- Hand-edited schema via psql/DBeaver: rejected — bypasses
  `flyway_schema_history`, so the change never reaches production.
- `SET ROLE apcs_migrator` by hand for convenience: rejected — same bypass,
  same production drift.
