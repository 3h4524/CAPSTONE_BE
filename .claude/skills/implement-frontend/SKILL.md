---
name: implement-frontend
description: Implement frontend changes for a task. Analyzes existing design language, follows project patterns, implements UI components using shadcn as the mandatory component library, pages, and client-side logic. Uses code-explorer agent and /shadcn skill for consistency.
---

# Implement Frontend

Implements frontend changes following project design language and conventions.

## Usage

Called by orchestrator for frontend or full-stack tasks. Can run in parallel with backend implementation.

## Input

- **task_description**: What needs to be implemented
- **acceptance_criteria**: List of requirements to satisfy
- **affected_files**: Files that need changes
- **design_context**: Existing design patterns to follow

## Process

1. **Use nextjs-best-practices skill first**
   - Apply Next.js App Router principles
   - Determine Server vs Client Components
   - Follow proper data fetching patterns
   - Apply routing conventions

2. **Analyze existing design language**
   - Read existing components for patterns
   - Identify typography hierarchy
   - Extract color palette and theme
   - Note spacing and layout patterns
   - Understand component structure

3. **Use `code-explorer` agent (if needed)**
   - Explore the existing codebase with CodeGraph for patterns
   - Ensures consistency with project design
   - Follows established patterns

3b. **Use /shadcn skill**
   - shadcn is MANDATORY for all UI components
   - Use shadcn primitives (Button, Input, Card, Dialog, Table, etc.)
   - Extend via Tailwind className, not by modifying shadcn source
   - Install missing components with `npx shadcn@latest add <component>`

4. **Implement changes**
   - Create/modify components using shadcn primitives
   - Follow naming conventions
   - Apply custom styling via Tailwind className on shadcn components
   - Implement client-side logic
   - Add proper TypeScript types
   - Handle errors appropriately

4. **Apply Karpathy guidelines**
   - Make surgical changes only
   - Verify assumptions about existing code
   - Avoid overcomplication
   - No premature abstractions

5. **Create tests**
   - Unit tests for components
   - Integration tests for user flows
   - Playwright tests for critical paths

## Output

Return implementation summary:

```json
{
  "files_created": [
    "src/components/LoginForm.tsx",
    "src/components/LoginForm.test.tsx"
  ],
  "files_modified": [
    "src/pages/auth/login.tsx",
    "src/lib/api-client.ts"
  ],
  "components_added": [
    "LoginForm",
    "PasswordInput"
  ],
  "tests_added": 5,
  "design_consistency": "Followed existing button styles, form layouts, and error handling patterns",
  "notes": "Used existing useAuth hook, no new abstractions needed"
}
```

## Integration Points

- Coordinates with backend agent on API contracts
- Shares type definitions
- Aligns on data models
- Confirms error handling approach

## Quality Standards

- ✅ Follows project design language
- ✅ TypeScript types (no `any`)
- ✅ Proper error handling
- ✅ Accessibility standards
- ✅ Responsive design
- ✅ Tests included
