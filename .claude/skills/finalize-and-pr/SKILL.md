---
name: finalize-and-pr
description: Finalize implementation by running quality checks (lint, typecheck, build, tests), running comprehensive code review, fixing issues, and creating PR. Final step in workflow.
---

# Finalize and Create PR

Final quality checks, code review, and PR creation.

## Worktree Policy

Use the current workspace by default. Only keep using `worktree_path` when the task was previously classified as complex, risky, cross-repo, or long-running.

## Usage

Called by orchestrator after implementation is complete. Ensures quality before PR creation.

## Input

- **ticket_number**: Jira ticket ID
- **implementation_summary**: Summary from frontend/backend agents
- **branch_name**: Git branch name
- **worktree_path**: Path if using worktree

If a worktree is used, its name/path should follow the repo convention `TICKET-shorttitle` and the worktree should be placed under `.claude/worktrees/`.

## Process

### Step 1: Run Quality Checks

```bash
# Type checking
pnpm typecheck

# Build verification
pnpm build

# Run tests
pnpm test

# MANDATORY: Run lint
pnpm lint
```

**CRITICAL**: `pnpm lint` is mandatory and must pass.

### Step 2: Comprehensive Code Review

Use `/comprehensive-code-review` skill:
- Spawns 7 specialized review agents
- Checks Karpathy guidelines compliance
- Reviews design, architecture, conventions
- Checks security, error handling, tests

### Step 3: Fix Issues

Address findings from code review:
- **Critical issues**: MUST fix before PR
- **High priority issues**: MUST fix before PR
- **Medium issues**: Fix if time permits
- **Low issues**: Document for future

Re-run quality checks after fixes.

### Step 4: Create Git Commit

```bash
# Stage specific files (not git add .)
git add <specific-files>

# Commit with conventional format (type(scope): description)
git commit -m "feat(<SCOPE>): Brief description

- Detailed change 1
- Detailed change 2"

# Push to remote
git push -u origin <branch-name>
```

### Step 5: Create Pull Request

```bash
gh pr create --title "[<TICKET>] Brief description (under 70 chars)" --body "$(cat <<'EOF'
## Jira Ticket
https://fpt-team-se17.atlassian.net/browse/<TICKET>

## Summary
- Change 1
- Change 2
- Change 3

## Acceptance Criteria
- [x] Criterion 1 - verified by test X
- [x] Criterion 2 - verified by test Y
- [x] Criterion 3 - verified manually

## Implementation Details
### Frontend
- Components added: LoginForm, PasswordInput
- Design consistency: Followed existing patterns

### Backend
- Endpoints added: POST /api/auth/login, POST /api/auth/logout
- Security: Password hashing, session tokens

## Test Plan
1. Run unit tests: `pnpm test`
2. Run type check: `pnpm typecheck`
3. Run build: `pnpm build`
4. Manual testing: [describe steps]

## Screenshots/Videos
[For UI changes, include screenshots or video]

## Breaking Changes
None / [describe if any]

## Review Notes
[Any specific areas reviewers should focus on]
EOF
)"
```

**IMPORTANT**: Do NOT add comments to the GitHub PR. Only the PR description.

### Step 6: Exit Worktree (if used)

```bash
# Keep worktree for potential PR revisions
ExitWorktree with action: "keep"
```

## Output

Return completion summary:

```json
{
  "pr_url": "https://github.com/UCTalent/uc-smile/pull/42",
  "pr_number": 42,
  "commit_sha": "abc123...",
  "quality_checks": {
    "typecheck": "passed",
    "build": "passed",
    "tests": "passed",
    "lint": "passed"
  },
  "code_review": {
    "critical_issues": 0,
    "high_issues": 0,
    "medium_issues": 2,
    "low_issues": 3,
    "status": "approved"
  },
  "jira_updated": false,
  "worktree_kept": true
}
```

## Quality Gates

**Must pass before PR creation:**
- ✅ Zero critical issues
- ✅ Zero high-priority issues
- ✅ All tests passing
- ✅ `pnpm lint` passing
- ✅ `pnpm typecheck` passing
- ✅ `pnpm build` succeeding
- ✅ Karpathy guidelines followed

## Error Handling

**If quality checks fail:**
1. Report which check failed
2. Show error output
3. Fix the issue
4. Re-run checks
5. Continue when all pass

**If code review finds critical/high issues:**
1. Report issues to orchestrator
2. Fix issues
3. Re-run code review
4. Continue when approved

**If PR creation fails:**
1. Check git status
2. Verify branch is pushed
3. Check gh CLI authentication
4. Retry with error details

**If Jira update fails:**
1. PR is still created (don't block on Jira)
2. Report Jira error
3. Suggest manual update
