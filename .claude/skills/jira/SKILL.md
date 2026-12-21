---
name: jira
description: "Orchestrate complete development workflow from Jira ticket to PR. Delegates to orchestrator agent with strict agent priority: custom agents → review agents → skills → general (last resort). Follows optimized workflow for better results with token savings."
---

# Jira Workflow Skill

Execute complete development workflow from Jira ticket to production-ready PR. This skill delegates to the orchestrator agent with strict agent priority for better results and token efficiency.

## Usage

```
/jira <TICKET-NUMBER>
/jira <TICKET-NUMBER> "additional context"
```

**Examples:**

```
/jira SCRUM-123
/jira SCRUM-456 "Focus on AI integration"
 /jira SCRUM-1 note: mobile-first approach
```

## What This Skill Does

1. **Parse input** → Extract ticket number and additional context
2. **Delegate to orchestrator** → Spawn orchestrator agent with ticket info (uses optimized agent priority)
3. **Monitor workflow** → Track progress through phases
4. **Report results** → Return PR link when complete

## Delegation

This skill uses the orchestrator agent to handle the workflow with strict priority:

```
Agent(orchestrator, {
  description: "Jira ticket workflow: <TICKET-NUMBER>",
  prompt: "Execute complete workflow for Jira ticket <TICKET-NUMBER>.

Input: <TICKET-NUMBER> <additional context>
Task: Jira ticket workflow

Follow the orchestrator workflow:
1. Fetch ticket from Jira MCP
2. Analyze requirements
3. Explore codebase
4. Plan with Karpathy guidelines
5. Debate & refine plan
6. Implement
7. Test (unit + Playwright)
8. Multi-agent review
9. Fix issues
10. Finalize (lint, build, test)
11. Push & create PR
12. Self-assign and wait for user review

Work autonomously. Report when PR is created.

CRITICAL AGENT PRIORITY (use in order):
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
| Ticket Number | Jira pattern | `SCRUM-123` |
| Additional Context | Optional text | `note: focus on mobile`, `focus: AI` |

## Workflow Output

```
✅ Jira ticket fetched: SCRUM-123 - Add user authentication
📋 Analyzing requirements...
🔍 Exploring codebase...
📝 Creating implementation plan...
🗣️ Debating plan...
✅ Plan refined
🏗️ Implementing...
🧪 Testing...
👀 Code review...
🔧 Fixing issues...
✨ Finalizing...
🚀 Pushed to GitHub
✅ PR #42 created: https://github.com/UCTalent/uc-smile/pull/42
👤 Self-assigned to PR
⏳ Waiting for your review...
```

## Error Handling

**Jira MCP unavailable:**
- Ask user to provide ticket details manually
- Or continue with minimal info

**Orchestrator fails:**
- Retry once with more context
- If still failing, report error and suggest manual approach

## Notes

- **Jira tickets** → Use this skill
- **Feature requests** → Use `/orchestrator` skill instead
- **Trivial fixes** → Skip plan, implement directly, still create PR
- **Strict agent priority followed** for better results and token savings
- **Workflow is strictly followed** - only deviate if user explicitly requests otherwise

## Related Skills

- `/orchestrator` - For feature requests (non-Jira)
- `/playwright-browser-testing` - For browser testing during workflow