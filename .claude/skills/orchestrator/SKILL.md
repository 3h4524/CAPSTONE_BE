---
name: orchestrator
description: Execute complete development workflow from feature request or enhancement to production-ready PR. Delegates to orchestrator agent that works autonomously as Product Owner, spawns domain-specific agents, and follows strict workflow without permission prompts.
---

# Orchestrator Skill - Fully Autonomous Product Owner

Execute complete development workflow from feature request or enhancement to production-ready PR. This skill delegates to the **orchestrator agent** that works as an autonomous Product Owner, spawns domain-specific agents, and executes the workflow without asking for permission.

## Worktree Policy

Use the current workspace by default. Only instruct downstream agents to use a worktree when the task is complex, risky, cross-repo, or likely to be long-running.

## Usage

```
/orchestrator <description>
/orchestrator <description> "additional context"
```

**Examples:**

```
/orchestrator "Add OAuth2 authentication"
/orchestrator "Improve page load performance by 50%" note: focus on mobile
```

## What This Skill Does

1. **Parse input** → Extract feature description and additional context
2. **Delegate to orchestrator agent** → Spawn orchestrator agent with feature request (works autonomously as Product Owner)
3. **Multi agent parallel** → Orchestrator agent handles analyze, plan, implement, test, review, fix, finalize, create PR with multi agent workflow
4. **Monitor workflow** → Track progress through phases
5. **Report results** → Return PR link when complete

## Delegation

This skill uses the **orchestrator agent** to handle the workflow with full autonomy:

```
Agent(orchestrator, {
  description: "Feature request workflow: <description>",
  prompt: "Execute complete workflow for feature request: <description>

Input: <description> <additional context>
Task: Feature request workflow

Follow the orchestrator workflow:
1. Analyze requirements
2. Explore codebase
3. Plan with Karpathy guidelines
4. Debate & refine plan (automatic parallel agents)
5. Implement (automatic domain-specific routing)
6. Test (unit + Chrome DevTools MCP + Playwright MCP, automatic)
7. Multi-agent review (automatic parallel)
8. Fix issues (automatic)
9. Finalize (lint, build, test - HARD GATES, automatic retry)
10. Push & create PR (automatic)
11. Wait for user review (automatic reporting)

WORK AUTONOMOUSLY. Report when PR is created.
ONLY ask for clarification when:
- Requirements are ambiguous or unclear
- Multiple valid approaches exist with significant tradeoffs
- Breaking changes are required
- Critical context is missing

CRITICAL AGENT PRIORITY (use in order - automatic):
1. Custom agents (.opencode/agent/)
2. Review agents: code-reviewer, silent-failure-hunter, security-review, type-design-analyzer, pr-test-analyzer, comment-analyzer
3. Skills: nextjs-best-practices, shadcn, implement-frontend, implement-backend, playwright-browser-testing
4. general agent (LAST RESORT ONLY)
```
})
```

## Input Format

| Input | Format | Example |
|-------|--------|---------|
| Feature Description | Free text | `"Add OAuth2 authentication"` |
| Additional Context | Optional text | `note: focus on security`, `focus: performance` |

## Workflow Output

```
✅ Feature request parsed: Add user authentication flow
📋 Analyzing requirements...
🔍 Exploring codebase
📝 Creating implementation plan...
🗣️ Debating plan...
✅ Plan refined
🏗️ Implementing...
🧪 Testing...
👀 Code review...
🔧 Fixing issues...
✨ Finalizing...
🚀 Pushed to GitHub
✅ PR #43 created: https://github.com/UCTalent/uc-smile/pull/43
👤 Self-assigned to PR
⏳ Waiting for your review...
```

## Error Handling

**Orchestrator fails:**
- Retry once with more context
- If still failing, report error and suggest manual approach

## Notes

- **Feature requests/enhancements** → Use this skill (works autonomously)
- **Jira tickets** → Use `/jira` skill instead
- **Trivial fixes** → Still creates PR, but may skip planning
- **Strict agent priority followed** for better results and token savings
- **Workflow is strictly followed** - only deviate if user explicitly requests otherwise
- **WORKS AUTONOMOUSLY** - does NOT ask "do you want to proceed?" during normal workflow

## Related Skills

- `/jira` - For Jira tickets
- `/playwright-browser-testing` - For browser testing during workflow
