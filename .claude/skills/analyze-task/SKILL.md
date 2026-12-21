---
name: analyze-task
description: Analyze Jira ticket requirements and determine complexity, domain (frontend/backend/full-stack), affected components, and implementation strategy. Applies Karpathy guidelines to plan surgical changes.
---

# Analyze Task

Analyzes Jira ticket to determine implementation approach, complexity, and resource allocation. Optimized for efficiency.

## Usage

Called by orchestrator after fetching Jira ticket. Provides analysis for planning.

## Input

- **ticket_info**: Structured ticket data from fetch-jira-ticket
- **codebase_context**: Optional context about current codebase state

## Process

1. **Determine ticket type**
   - Bug fix / New feature / Enhancement / Technical debt / Refactoring

2. **Identify domain**
   - Frontend: UI, components, pages, styling, client-side logic
   - Backend: API, database, business logic, server-side
   - Full-stack: Both frontend and backend changes
   - Infrastructure: DevOps, CI/CD, configuration
   - Testing: Test-only changes

3. **Assess complexity**
   - Simple: < 3 files, < 100 lines, clear path
   - Medium: 3-5 files, some decisions, 100-500 lines
   - Complex: > 5 files, > 500 lines, architectural decisions

4. **Apply Karpathy guidelines**
   - Surface assumptions needing verification
   - Define clear success criteria
   - Plan surgical changes (minimal scope)
   - Avoid overcomplication and premature abstraction

5. **Identify affected components**
   - List likely changed files/modules
   - Note integration points and dependencies

6. **Determine resource needs**
   - Frontend/backend agents required?
   - Parallel execution possible?
   - Specialized agents needed (testing, security)?

## Output

Return structured analysis:

```json
{
  "ticket_type": "feature",
  "domain": "full-stack",
  "complexity": "medium",
  "estimated_files": 4,
  "estimated_lines": 350,
  "needs_worktree": true,
  "affected_components": ["file1.ts", "file2.tsx", "file3.test.ts"],
  "resource_allocation": {
    "frontend_agent": true,
    "backend_agent": true,
    "parallel_execution": true
  },
  "karpathy_analysis": {
    "assumptions": ["Assumption 1", "Assumption 2"],
    "success_criteria": ["Criterion 1", "Criterion 2"],
    "surgical_scope": "Minimal necessary changes only"
  }
}
```

## Decision Rules

**Worktree needed if:** Complexity medium/complex OR > 3 files affected OR architectural changes

**Parallel agents if:** Domain is full-stack AND frontend/backend are independent

**Note:** Please follow the orchestrator workflow strictly. Only deviate if user explicitly requests otherwise.