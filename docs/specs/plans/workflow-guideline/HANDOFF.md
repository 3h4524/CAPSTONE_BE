# Handoff: Onboarding checklist and page guides

## Goal and approved direction

- Add a Dashboard onboarding checklist for new sellers, with completed tasks crossed off and progress retained per user.
- Add page guides in this order: API Keys, Batches, Mockups. Workflows is a page guide too, but comes last because its UI and execution states are complex.
- Page guides auto-open when never completed or skipped. Skipping suppresses future auto-open; closing midway resumes at the saved step. Each page has a replay action.
- Persist progress per user in the backend. Use React Joyride v3 for page tours. Guide copy must have EN/VI parity.
- Only hard rule: never touch the shared dev/prod database. Local Docker Postgres is the development database, and the dev stack (API + Next dev server) runs as needed to verify work.

## Delivered

### Backend — `CAPSTONE_BE`, branch `feat/onboarding-guides`

- Migration `migrations/V202611171930__user_onboarding_progress.sql`: table `user_onboarding_progress` (`user_id` PK/FK, `guide_progress jsonb`, `checklist_dismissed bool`, timestamps).
- `Application/Features/Onboarding/` — service, validation rules, request/response DTOs, errors.
- `Application/Abstractions/Persistence/IOnboardingProgressRepository.cs`.
- `Infrastructure/Persistence/Repositories/OnboardingProgressRepository.cs` — raw SQL JSONB read/write plus one `EXISTS` query for the checklist signals.
- `API/Controllers/OnboardingController.cs` — `GET` and `PUT /api/profile/onboarding`, `[Authorize]`.
- `Common/Constants/OnboardingGuideStatuses.cs`; DI registrations in `Application` and `Infrastructure`.
- `tests/APCS.Application.UnitTests/Features/Onboarding/OnboardingProgressServiceTests.cs` — 9 tests.
- Checklist signals are computed server-side from the real tables (`api_keys`, `batches`, `mockup_templates`, `workflow_runs`), so a step cannot be ticked without the data behind it.

### Frontend — `CAPSTONE_FE-guide`, branch `feat/workflow-guideline`

- `react-joyride@^3.2.0` added.
- Types/api/hooks: `src/types/onboarding.ts`, `src/api/onboarding.ts`, `src/hooks/queries/use-onboarding-progress.ts`, `src/hooks/mutations/use-update-onboarding-progress.ts`.
- State and logic: `src/stores/onboarding-guide.ts`, `src/helpers/onboarding-guide.ts` (`needsGuide`, `guideStartStep`), `src/hooks/use-page-guide.ts`, `src/hooks/use-is-desktop.ts`.
- UI: `src/components/commons/onboarding/page-guide.tsx` (Joyride wrapper), `guide-replay-button.tsx`, rewritten `src/components/dashboard/onboarding-checklist.tsx`.
- `src/constants/onboarding.ts` holds guide versions, steps/selectors, and the checklist mapping; `data-guide="<page>.<anchor>"` anchors live on the four pages.
- EN/VI copy for `pageGuides.*` and `dashboard.onboarding.*`, in parity.
- Tests: `src/helpers/onboarding-guide.test.ts`, `src/stores/onboarding-guide.test.ts` (13 tests).

### Behaviour as shipped

- Auto-open only on non-phone; Workflows additionally needs >= 1024px.
- `next`/`last` labels are Next/Done; `showProgress` was dropped because skipped steps made the counter misleading.
- Skip → status `skipped`, no future auto-open. Close → status `active`, resumes at the saved step. Finish → `completed`. Replay always restarts at step 0.
- A closed guide is dismissed for the session so the auto-open effect cannot immediately reopen it.
- The checklist hides when dismissed or when all four signals are true.

### Verification

- BE: `dotnet build Capstone.sln` clean; the new suite passes (9/9). Full solution run: only the 5 known `ProcessVideoQualityEvidenceRunnerTests` failures (they need `pwsh`, absent on Linux).
- FE: `tsc --noEmit` clean, `pnpm build` succeeds, full Vitest suite green (2350 tests).
- Browser checks on `localhost:3001` against the local API: auto-open, resume after close, skip suppression, replay, checklist 0/4 → 3/4 tick-off, dismiss persistence, card hidden at 4/4, no auto-open at 390px, Workflows blocked at 900px, all four tours in EN and VI.

### Database note

The migration was applied to the local `apcs-local-pg` container only, by `psql` against `localhost:5433`. The shared dev and production databases were never touched; they receive the table from the Flyway migration after merge.

## Local runtime state (2026-11-17, refreshed)

- `apcs-local-pg` (pgvector/pg18, port 5433, database `apcs`, volume `apcs-local-pgdata`) is the development database. It was stale/broken (missing `features`, `ai_character_models` from an incomplete restore), so it was rebuilt from `migrations/V1__baseline.sql`, `V2__seed_catalog.sql` and every later migration in order; 87 tables now. The previous data is backed up at `~/fpt/.local-db/apcs-before-guide-20261117.dump`.
- `apcs-redis` (redis:7-alpine, port 6379) runs for the API cache; `apcs-e2e-postgres` (55432) and `apcs-e2e-redis` (56379) from `CAPSTONE_BE/scripts/e2e/docker-compose.yml` also stay up. The E2E Postgres uses tmpfs, so its data is gone whenever it is recreated.
- API runs through `~/fpt/.local-db/run-be.sh`, which sources `be-local.env` (`Host=localhost:5433`, `Database=apcs`, `ASPNETCORE_ENVIRONMENT=Local`, `ASPNETCORE_URLS=http://localhost:5291`, `Cors__AllowedOrigins=http://localhost:3001`). `Local` means `appsettings.Development.json` does not load, so the CORS environment variable is honored.
- FE previously ran on port 3001 (matches `App__BaseUrl` and CORS); `NEXT_PUBLIC_API_BASE_URL=http://localhost:5291` lives in `~/fpt/.local-db/fe-local.env`.
- `dotnet compose` on the BE repo fails because Compose auto-reads `CAPSTONE_BE/.env` and its invalid syntax; start local containers with `docker run` instead.

## Important constraints

- Never read/use `CAPSTONE_BE/.env` for connections and never apply anything to the shared dev or production database. Schema work goes through `migrations/` files; on the local DB they are applied with `psql` inside `apcs-local-pg` or Flyway against port 5433.
- The dev stack may run: `~/fpt/.local-db/run-be.sh` for the API and `pnpm dev` in the FE worktree on port 3001. Stop only your own PIDs (`kill <pid>`), never `pkill -f`/`killall`.
- FE lint may rewrite files under this repo; scope lint to touched files. Run tests only when the change or the user calls for them.
- Follow repo schema and generated-code rules; inspect `CAPSTONE_BE/AGENTS.md` before changing persistence further.

## Open items

- The PRs are opened per repo (FE into `merge-version-mc4`, BE into `merge-version-sc4`); nothing has been merged yet.
- Integration/E2E suites were not exercised against a freshly migrated database; only the local runtime and unit tests were.

## Session note

OpenCode `opencode/inkling-2-small-free#high` was used first and stopped after it unexpectedly started the local API. That process was terminated and the local database containers stayed up for this session.

The restrictions above were relaxed on 2026-11-17 at the user's request: development runs against the local Docker database with the API and Next dev server up; the only hard rule left is to never touch the shared dev or production database.
