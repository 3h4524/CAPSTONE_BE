---
name: security-owasp
description: "OWASP Top 10 security review for CAPSTONE_FE/CAPSTONE_BE. Mandatory before PR when a change touches authentication, authorization, user data, file uploads, webhooks, or external API calls. Delegates detail checks to the security-review agent and maps every finding to an OWASP category."
---

# OWASP Security Review Skill

Review changed code against the OWASP Top 10 (2021), mapped to this stack
(Next.js 16 FE + ASP.NET Core 8 BE). A Critical finding blocks the PR.

## Workflow

1. Scope the diff: auth, authorization, user data, uploads, webhooks, external
   calls, config, dependencies. Pure presentational changes still get the
   XSS/secrets pass (A02/A03).
2. Walk the table below; collect evidence per row (codegraph/grep/file:line),
   not assumptions.
3. Report each finding as: Location (`file:line`) · OWASP/CWE · exploit
   scenario · impact · concrete fix. Severity: Critical (exploitable now),
   High (specific conditions), Medium (defense-in-depth).

## OWASP Top 10 — checks for this project

| # | Category | Check here | Evidence |
|---|---|---|---|
| A01 | Broken Access Control | Every protected BE controller requires authentication; ownership/role checks live in Application services (seller vs admin), never trust client-passed IDs. Internal endpoints (`InternalAiShotController`, `InternalMediaJobsController`) must not be anonymous. FE hiding a button or `robots: noindex` is not access control. | `API/Controllers/`, service-layer checks via codegraph |
| A02 | Cryptographic Failures | Passwords hashed with `IPasswordHasher<User>`; password-reset tokens stored hashed, never plaintext. Secrets only from env/user-secrets (`.env` gitignored; `opencode.json` uses `{env:...}`); never committed. Verify prod profile forces HTTPS. | `Infrastructure/DependencyInjection.cs`, `AccountService.cs`, `JwtService.HashPasswordResetToken` |
| A03 | Injection | EF Core queries stay parameterized — no interpolated/raw SQL (`FromSqlRaw` only with parameters), no shell string-building in `media-worker`. FE input validated by zod schemas before sending. | grep `FromSqlRaw`, `$"` SQL, `exec(`/`spawn(` |
| A04 | Insecure Design | Rate limiting enabled per profile on auth/assistant/webhook endpoints; validation at both FE (zod) and BE (DTOs); global error handling returns no stack traces to clients. | `API/Extensions/ApiRateLimiting.cs`, `RateLimitingOptions` |
| A05 | Security Misconfiguration | CORS is an explicit allowlist (`AllowedOrigins`; Development = `http://localhost:3000` only). No debug endpoints in prod. Known gap: FE sets no security headers/CSP in `next.config.ts` yet — hardening item, not a silent pass. | `ConfigurationKeys`, `API/Program.cs`, `appsettings.*.json` |
| A06 | Vulnerable & Outdated Components | Lockfiles pinned in both repos; Dependabot watches `origin`. Run audits before release. | `pnpm audit`, `dotnet list package --vulnerable --include-transitive` |
| A07 | Identification & Authentication Failures | Tokens live only in HttpOnly cookies; the FE client (`src/api/client.ts`, `withCredentials`) never reads or stores tokens and retries once after refresh on 401. Check login/reset endpoints for rate-limit + reset-token expiry/reuse. | `src/api/client.ts`, `AuthService`, `AuthController` |
| A08 | Software & Data Integrity Failures | RAG document uploads validate type/size; webhook/callback controllers (PayOs, MiniMax, Ideogram) verify signatures before processing; CI gates (lint/tsc/build, `dotnet test`) merge-block. | Ingest pipeline in `Infrastructure/Services`, callback controllers |
| A09 | Security Logging & Monitoring Failures | Auth/security events logged without tokens, passwords, or PII; FE logs only via `helpers/log.ts`. E2E run reports persist in `test_report_runs`. | `helpers/log.ts`, BE logging config |
| A10 | Server-Side Request Forgery | Server-side fetches of user/external URLs (media generation, callbacks, RAG source URLs) allowlist scheme/host and block private ranges, with timeouts. | Media/RAG services in `Infrastructure`, `media-worker/` |

## Frontend specifics

- No user HTML rendered unescaped. Audit every `dangerouslySetInnerHTML`:
  currently only two static internal uses — theme boot script
  (`src/app/layout.tsx`) and JSON-LD (`src/components/seo/json-ld-scripts.tsx`).
  Any new use with user data is Critical until sanitized.
- Never store tokens in `localStorage`/Zustand; auth state is server-owned via
  cookies + TanStack Query. `NEXT_PUBLIC_*` vars are public by definition.
- Forms: RHF + zod schema per field; server re-validates everything.

## Backend specifics (.NET 8)

- Authorization attributes/policies on controllers + ownership checks in
  services; assume every route param is attacker-controlled (IDOR pass).
- Never return raw exception messages/stack traces; map to problem details.
- EF Core parameterized queries only; schema changes only via Flyway
  migrations (see `AGENTS.md` in this repo), never ad-hoc DDL.

## Verified baseline (re-check each review, do not assume)

- HttpOnly-cookie auth end-to-end (FE client never touches tokens).
- `PasswordHasher<User>` for passwords; reset tokens hashed at rest.
- Explicit CORS allowlist; per-endpoint rate-limit policies exist
  (rate limiter is off in `Development` by design — confirm enabled in prod).
- No secrets in either git repo (this bundle was grep-scanned before commit).

## Known gaps (track, do not hide)

- FE: no CSP/security headers in `next.config.ts` yet.
- BE: rate limiting disabled under `Development` — intended locally, must be
  verified on in the deployment environment profile.
