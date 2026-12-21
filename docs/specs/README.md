# Feature specs (BE)

A spec is the contract for one feature, written before or alongside
implementation: problem, scope, requirements, endpoint/tool contracts,
acceptance criteria. Specs live next to the code they describe;
architecture-level decisions that outlive a feature go to
[`docs/adr/`](../adr/) instead (e.g. ADR 0001 for RAG caching, ADR 0002 for
layering, ADR 0003 for schema management).

## Naming and required sections

File name: `spec-<feature>.md`. Every spec contains:

1. **Status** — `Draft` / `Implemented` / `Superseded by ...`, plus source
   ticket/PR when known.
2. **Context** — the problem and who it affects (seller, admin, system).
3. **Scope** — in scope / out of scope.
4. **Requirements** — functional behaviour, endpoint contracts, and
   non-functional constraints (security per OWASP mapping in
   `docs/ai-tooling/README.md` §6, performance, resumability).
5. **Design** — feature service, repositories, external providers, events.
6. **Acceptance criteria** — checklist form, each item verifiable by a
   reviewer or a test (`dotnet test Capstone.sln`).

## Index

| Spec | Status | Summary |
|---|---|---|
| [`spec-assistant-chatbot.md`](spec-assistant-chatbot.md) | Implemented (example) | Podi assistant API: SSE turns, resumable Redis streams, RAG FAQ tools, seller workflow tools, confirm/reject actions |

## Templates (starting point for every new feature)

- [`_template-spec.md`](_template-spec.md) — copy to `spec-<feature>.md`.
- [`../adr/_template-adr.md`](../adr/_template-adr.md) — copy to
  `docs/adr/NNNN-<slug>.md` for durable architecture decisions.

## Feature plan docs — `plans/`

Per-feature working documents (phased plans, test cases, reports,
screenshots) brought in from the team workspace `plans/`:

| Folder | Contents |
|---|---|
| `plans/assistant-chatbot/` | Phased plan (B0–B8 handled in `03-backend.md`), resumable-stream & guardrail rounds, E2E reports, FAQ corpus docs |
| `plans/devops-deploy/` | Azure VM + Docker deploy plan, Flyway/CI/CD/backup runbooks, decisions (the prod-secrets JSON is intentionally not committed) |
| `plans/security-gate/` | Security audit baseline for both repos + CI gate proposal |
| `plans/workflow-guideline/` | Workflow system report (both engines) + onboarding backend handoff |
| `plans/workflow-run-effects/` | Run-effects test cases and manual test script |

The FE-only `plans/app-i18n/` folder lives in `CAPSTONE_FE/docs/specs/plans/`.
Once a feature ships, its durable behaviour is distilled into a spec above
and/or an ADR in `docs/adr/`; the plan folder stays as the audit trail.
