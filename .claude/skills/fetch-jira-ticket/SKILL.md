---
name: fetch-jira-ticket
description: Fetch Jira ticket details using MCP tools. Returns ticket information including summary, description, acceptance criteria, status, and labels.
---

# Fetch Jira Ticket

Fetches complete Jira ticket information using Jira MCP tools. Optimized for efficiency.

## Usage

This skill is called by orchestrator agents. It fetches ticket details from Jira.

## Input

- **ticket_number**: Jira ticket ID (e.g., SCRUM-123)

## Process

1. **Fetch ticket using Jira MCP**
   ```
   jira-cloud_jira_get_issue({ issueKey: ticket_number })
   ```

2. **Extract key information**
   - Ticket key
   - Summary
   - Description
   - Acceptance criteria (first 3 items max for efficiency)
   - Labels

3. **Parse acceptance criteria**
   - Extract testable requirements
   - Identify success metrics
   - List expected outcomes

## Output

Return structured ticket information:

```json
{
  "key": "SCRUM-123",
  "summary": "Add user authentication",
  "description": "Full description...",
  "acceptance_criteria": ["Criterion 1", "Criterion 2", "Criterion 3"],
  "labels": ["frontend", "backend"]
}
```

## Error Handling

- If ticket not found: Return error with ticket number
- If MCP not configured: Report configuration issue
- If access denied: Report permission issue