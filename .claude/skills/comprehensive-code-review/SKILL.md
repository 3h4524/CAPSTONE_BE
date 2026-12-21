---
name: comprehensive-code-review
description: "Orchestrate multiple specialized review agents to comprehensively review code changes. Uses dedicated review agents (code-reviewer, silent-failure-hunter, security-review, type-design-analyzer, pr-test-analyzer, comment-analyzer) for efficiency. Integrates Karpathy guidelines. Use before commits, PRs, or when user requests comprehensive review."
---

# Comprehensive Code Review Skill

Orchestrates multi-perspective code review using specialized agents. Catches issues across design, architecture, conventions, security, and quality.

**IMPORTANT: Please follow this workflow strictly. Only deviate if the user explicitly requests otherwise.**

## AGENT PRIORITY SYSTEM

**Always use the highest priority agent available. Only fall back when no specific agent exists.**

### Priority 1: Review Agents (custom, .opencode/agent/)

| Agent | Purpose | When to Use |
|-------|---------|-------------|
| `convention-reviewer` | Rules/conventions compliance (CAPSTONE_FE/rules/ 01–08) | Always |
| `code-reviewer` | Code quality, bugs, conventions | Always |
| `silent-failure-hunter` | Error handling, failure modes | Always |
| `security-review` | Security vulnerabilities | Auth/data changes (MANDATORY) |
| `type-design-analyzer` | TypeScript type safety | Type changes |
| `pr-test-analyzer` | Test coverage quality | Test changes |
| `comment-analyzer` | Comment quality and accuracy | Documentation |

### Priority 2: System Design

| Agent | Purpose | When to Use |
|-------|---------|-------------|
| `system-design` | Architecture review, patterns | Complex architecture, plan review |

### Priority 3: General Agent (LAST RESORT ONLY)

Use `general` ONLY when no review agent exists for the aspect needed.

---

## WORKFLOW

### Step 1: Identify Changed Files

```bash
git diff --name-only HEAD
git diff --cached --name-only
```

### Step 2: Karpathy Guidelines Check

Before spawning agents, manually check:

- ✅ Assumptions stated explicitly?
- ✅ Minimum code that solves the problem?
- ✅ Surgical changes (touch only what's necessary)?
- ✅ Clear, verifiable success criteria?

Document any violations found.

### Step 3: Spawn Review Agents (Parallel)

Spawn all review agents in parallel using the `task` tool:

```
1. task(convention-reviewer, { files: <changed_files>, repo: <repo> })
2. task(code-reviewer, { files: <changed_files> })
3. task(silent-failure-hunter, { files: <changed_files> })
4. task(security-review, { files: <changed_files> }) // if auth/data
5. task(type-design-analyzer, { files: <ts_files> }) // if TS changes
6. task(pr-test-analyzer, { files: <test_files> })
7. task(comment-analyzer, { files: <changed_files> })
```

### Step 4: Collect & Synthesize Findings

Categorize by severity:

| Severity | Meaning | Examples |
|----------|---------|----------|
| 🔴 Critical | Security, data loss, breaking changes | SQL injection, empty catch blocks |
| 🟡 High | Bugs, architecture violations, poor error handling | Missing null check, memory leak |
| 🟢 Medium | Convention violations, code quality | Naming inconsistency, missing comment |
| 🔵 Low | Style preferences, minor improvements | Formatting, minor cleanup |

### Step 5: Present Results

```markdown
# Code Review Results

## Summary
- Files reviewed: X
- Critical: X | High: X | Medium: X | Low: X

## Karpathy Guidelines Check
[Pass/Fail with specific notes]

## Issues by Severity

### 🔴 Critical
1. [file:line] - Issue description and fix suggestion

### 🟡 High
1. [file:line] - Issue description and fix suggestion

### 🟢 Medium
1. [file:line] - Issue description and fix suggestion

## Recommendations
1. Action item 1
2. Action item 2

## Approval Status
- [ ] Critical issues resolved
- [ ] High priority issues resolved
- [ ] Ready for commit/PR
```

### Step 6: Fix Issues (If Requested)

Fix critical/high issues first, then re-review if needed.

---

## TOKEN-SAVING TIPS

1. **Batch parallel agents** in single message (spawn all at once)
2. **Use plugin agents first** (optimized for efficiency)
3. **Skip redundant checks** (plugin agents cover different aspects)
4. **Be concise in prompts** - only necessary context needed
5. **Reuse findings** - don't re-check same issues

---

## QUALITY GATES

Minimum requirements for approval:

| Gate | Requirement |
|------|-------------|
| Critical Issues | Zero (must fix) |
| High Priority | Zero (or documented exception) |
| Karpathy Guidelines | Followed |
| Tests | All passing |

---

## WHEN TO USE

✅ **Use when:**
- Before creating commits
- Before creating PRs
- After implementing features
- User asks for "code review"

❌ **Skip when:**
- Just reading code (not reviewing)
- User asks for explanation only
- No code changes to review

---

## ERROR HANDLING

| Scenario | Action |
|----------|--------|
| Agent fails | Retry once with more context |
| Partial failure | Continue with available results, report failures |
| No changes detected | Report "No changes to review" |

---

## IMPORTANT NOTES

- **Please follow this workflow strictly** - only deviate if user explicitly requests otherwise
- **Parallel execution** - launch all agents simultaneously for speed
- **Actionable feedback** - always provide file:line references
- **Severity-based** - prioritize critical and high issues
- **Iterative** - re-review after fixes if needed
