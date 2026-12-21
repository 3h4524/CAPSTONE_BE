# Spec: <Feature name>

<!-- Template: copy to docs/specs/spec-<feature-slug>.md and fill in.
     Keep sections that apply; delete rows that do not. Link the source
     ticket/PR once known. Durable architecture choices go to docs/adr/. -->

- Status: Draft | Implemented | Superseded by <spec/ADR>
- Ticket: SCRUM-<nnn>
- Area: <screen/component (FE) or service (BE)>

## Context

<Problem and who it affects (seller, admin, system). What happens today
without this feature?>

## Scope

- In: <...>
- Out: <explicitly excluded behaviour — prevents scope creep>

## Requirements

### Functional

1. <Behaviour, stated so a reviewer can test it>
2. <Endpoint/UI contract, states, error cases>

### Non-functional

- Security: <OWASP A01–A10 items that apply; see docs/ai-tooling/README.md §6>
- Loading/UX: <skeleton/pending states, accessibility>
- Performance: <budgets, caching, polling/streaming>

## Design

<Components/hooks/stores (FE) or services/repositories/providers (BE),
API contracts, events, migrations. Reference ADRs that constrain this
feature.>

## Acceptance criteria

- [ ] <Verifiable outcome>
- [ ] <Verifiable outcome: edge case — missing data, unauthorized role,
      expired state>
- [ ] Tests green (FE: lint + tsc + build; BE: dotnet test)

## Risks & rollout

<Known risks, feature flags/migration order, rollback path.>
