# AI-Assisted Development Tooling (BE)

Shared AI tooling used by the team during development, committed to this repo so
any member (and reviewer) can reproduce the same setup. Nothing in this bundle
contains secrets: the Jira token is injected from the environment
(`{env:JIRA_API_TOKEN}` in `opencode.json` at the repo root). This complements
the pre-existing `.agent/prompts/` + `.agent/workflows/` library.

## 1. Skills — `.claude/skills/` (7 project skills)

| Skill | Purpose |
|---|---|
| `fetch-jira-ticket` | Fetch a SCRUM ticket (summary, acceptance criteria) via the Jira MCP server |
| `analyze-task` | Size a ticket (small/large, FE/BE/full-stack) before planning |
| `orchestrator`, `implement-backend` | End-to-end implementation workflows delegating to specialist agents |
| `comprehensive-code-review`, `finalize-and-pr` | Multi-agent review (bugs, security, types, silent failures, tests) then test/build/PR |
| `security-owasp` | OWASP Top 10 (2021) security review mapped to this stack; mandatory for auth/data/API/upload/webhook changes, Critical findings block the PR (see §6) |
Skills are split by repo: FE-only skills (`implement-frontend`, `shadcn`,
`nextjs-best-practices`, `nextjs-seo-ssr`, `playwright-browser-testing`, and
the 7 vendored design skills under `.agents/skills/` with `skills-lock.json`)
live in the sibling repo `CAPSTONE_FE`. Shared workflow skills (`fetch-jira-ticket`,
`analyze-task`, `orchestrator`,
`comprehensive-code-review`, `finalize-and-pr`, `security-owasp`) live in both
repos because they cover ticket/review flows across FE+BE.

## 2. Agents — `.opencode/agent/` (16) + `.opencode/command/review-pr.md`

- Planning/design: `analyzer`, `planner`, `debater`, `system-design`, `code-explorer`
- Execution: `orchestrator`, `fullstack-orchestrator`, `github-flow`
- Review: `code-reviewer`, `security-review`,
  `silent-failure-hunter`, `type-design-analyzer`, `pr-test-analyzer`,
  `comment-analyzer`, `testing`
- Specialists: `jira-fetcher`

FE-specific agents live in `CAPSTONE_FE`: `convention-reviewer` (enforces FE
`rules/01`–`09`) and `chrome-testing` (Chrome DevTools against the FE).

## 3. MCP servers — `opencode.json` (repo root)

| Server | Package | Used for |
|---|---|---|
| `jira-cloud` | `mcp-server-jira-cloud` | Read SCRUM tickets from `fpt-team-se17.atlassian.net` (acceptance criteria → implementation) |
| `playwright` | `@playwright/mcp` (Chromium) | Live browser automation against the running FE: snapshots, screenshots, interaction checks |
| `chrome-devtools` | `chrome-devtools-mcp` (headless, isolated) | Console logs, network, performance tracing, Lighthouse on the FE served against this API |
| `codegraph` | `codegraph serve --mcp` | Indexed knowledge graph of the workspace; `codegraph_explore` returns verbatim source + call paths in one call |

Setup per developer (never commit the token):

```sh
export JIRA_EMAIL="<you@example.com>"
export JIRA_API_TOKEN="<Atlassian API token>"
opencode   # run from repo root; MCP servers start from opencode.json
```

If the bundled Chromium is unavailable locally, add a local
`--executable-path` (Playwright) / `--executablePath` (Chrome DevTools) pointing
at a local Chrome binary.

## 4. Memory layers (how the assistant "remembers" this project)

| Layer | Where | Committed? | Role |
|---|---|---|---|
| Repo instructions | `AGENTS.md` + `CLAUDE.md` in this repo | Yes | Authority order (user request > source > `docs/ARCHITECTURE.md` > `CONTRIBUTING.md` > `docs/TESTING.md` > `.agent/`), schema-change workflow via Flyway migrations, local-environment pitfalls (CORS `;` separator, shared dev DB) |
| Architecture docs | `docs/ARCHITECTURE.md`, `docs/TESTING.md`, `docs/DEPLOYMENT.md`, `docs/ASSISTANT.md` | Yes | Canonical knowledge the assistant must read before editing (per the task table in `AGENTS.md`) |
| Prompt/workflow library | `.agent/prompts/`, `.agent/workflows/` | Yes | Reusable task aids that reference the docs above instead of overriding them |
| Skills & agents | `.claude/skills/`, `.opencode/agent/` (this change) | Yes | Reusable workflows so every member gets the same behaviour |
| Global/personal | `~/.config/opencode/AGENTS.md` | No (per developer) | Cross-repo defaults (e.g. always use CodeGraph first) |
| Session history | `~/.local/share/opencode/opencode.db` | No (per developer) | Episodic memory of past sessions on that machine |
| Code index | `.codegraph/codegraph.db` (workspace root, generated) | No — regenerate with `codegraph init` | Precomputed AST/call graph so code questions cost one query, not dozens of greps |
| Working plans | `docs/specs/plans/` in this repo (brought in from workspace `plans/`) | Yes | Per-feature plan docs: phased tasks, test cases, E2E/guardrail reports, screenshots — the raw material specs are distilled from |

## 5. Architecture Decision Records — `docs/adr/`

- `0001-rag-query-caching.md` (Accepted 2026-10-29): repeated FAQ questions
  kept hitting the Gemini embeddings quota (HTTP 429) during assistant testing.
  Decision: two Redis decorator caches — `MemoizedEmbeddingProvider` (per
  normalized query, 24 h TTL) and `CachedRagSearchService` (faq/policy only,
  10 min TTL, generation-token invalidation on ingest/activation) — leaving
  `RagService` unchanged and degrading gracefully on cache failure.
  Alternatives considered and rejected: embeddings-only cache, caching inside
  `RagService`, prefix-delete invalidation (Redis scan + write races).
- `0002-feature-services-and-layering.md`: feature services
  (`I{Feature}Service`) + repository pattern, one-way layer dependencies
  (Domain ← Application ← Infrastructure/API), API as composition root only.
- `0003-database-first-flyway-schema.md`: SQL migrations are the schema
  source of truth; EF models are generated by the scaffold and never
  hand-edited; no EF migrations or ad-hoc DDL on the shared dev DB.
- New features start from the templates `docs/specs/_template-spec.md` and
  `docs/adr/_template-adr.md`; per-feature plan docs live in
  `docs/specs/plans/` (brought in from the team workspace).

## 6. Security review — OWASP Top 10 (2021)

Every change touching authentication, authorization, user data, uploads,
webhooks, or external calls must pass the `security-owasp` skill
(`.claude/skills/security-owasp/SKILL.md`), executed by the `security-review`
agent. Findings are reported as `file:line` · OWASP/CWE · exploit scenario ·
impact · fix; a Critical finding blocks the PR.

| OWASP | Control / evidence in this system |
|---|---|
| A01 Broken Access Control | Auth + ownership enforced in Application services; internal endpoints (`InternalAiShotController`, `InternalMediaJobsController`) must not be anonymous; client-passed IDs never trusted |
| A02 Cryptographic Failures | Passwords via `IPasswordHasher<User>` (`Infrastructure/DependencyInjection.cs`, `AccountService.cs`); reset tokens stored hashed (`JwtService.HashPasswordResetToken`); secrets env-only, `.env` gitignored |
| A03 Injection | EF Core parameterized queries only; no interpolated/raw SQL (`FromSqlRaw` with parameters only); no shell string-building in `media-worker` |
| A04 Insecure Design | Per-endpoint rate limiting (`API/Extensions/ApiRateLimiting.cs`, `RateLimitingOptions`); FE(zod)+BE(DTO) validation; no stack traces to clients. Limiter is off in `Development` by design — verify enabled in prod |
| A05 Security Misconfiguration | Explicit CORS allowlist (`AllowedOrigins`; Development: `localhost:3000` only via `appsettings.Development.json`). Known gap: FE security headers/CSP not set in `next.config.ts` yet |
| A06 Vulnerable Components | NuGet lockfiles pinned + Dependabot on `origin`; `dotnet list package --vulnerable --include-transitive` before release |
| A07 Auth Failures | JWT + HttpOnly cookies set by BE; FE client never reads/stores tokens (`src/api/client.ts`), one refresh-retry on 401; login/reset endpoints rate-limited |
| A08 Integrity Failures | RAG upload type/size validation; webhook signature verification (PayOs/MiniMax/Ideogram callbacks); schema changes only via Flyway migrations, CI gates merge-block `dotnet test` |
| A09 Logging & Monitoring | Security events logged without tokens/PII; E2E reports persist in `test_report_runs` (survive the machine) |
| A10 SSRF | Server-side external fetches (media generation, callbacks, RAG source URLs) allowlist scheme/host, block private ranges, timeout |

## 7. Evidence in this repo

- Quality gate enforced by the `finalize-and-pr` skill: `dotnet test Capstone.sln`
  before any PR; integration fixtures provision their own schema.
- Assistant/RAG behaviour governed by ADR 0001 and `docs/ASSISTANT.md`, with
  unit/integration coverage under `tests/`.
