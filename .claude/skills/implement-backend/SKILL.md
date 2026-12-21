---
name: implement-backend
description: Implement backend changes for a task. Handles API endpoints, business logic, database operations, validation, and server-side functionality. Uses system-design agent for complex features.
---

# Implement Backend

Implements backend changes including APIs, business logic, and data layer.

## Usage

Called by orchestrator for backend or full-stack tasks. Can run in parallel with frontend implementation.

## Input

- **task_description**: What needs to be implemented
- **acceptance_criteria**: List of requirements to satisfy
- **affected_files**: Files that need changes
- **api_contracts**: Expected API interfaces (if coordinating with frontend)

## Process

1. **Analyze existing patterns**
   - Review existing API structure
   - Identify data models and schemas
   - Note validation patterns
   - Understand error handling approach
   - Check authentication/authorization patterns

2. **Use `system-design` agent for complex features**
   - Invoke for architectural guidance
   - Get recommendations on patterns
   - Ensure consistency with codebase

3. **Implement changes**
   - Create/modify API endpoints
   - Implement business logic
   - Add database operations (queries, migrations)
   - Add validation and sanitization
   - Implement proper error handling
   - Add authentication/authorization checks
   - Use proper TypeScript types

4. **Apply Karpathy guidelines**
   - Make surgical changes only
   - Verify assumptions about data models
   - Avoid overcomplication
   - No premature abstractions
   - Define clear success criteria

5. **Security considerations**
   - Input validation
   - SQL injection prevention
   - Authentication checks
   - Authorization enforcement
   - Rate limiting (if needed)
   - Secure password handling

6. **Create tests**
   - Unit tests for business logic
   - Integration tests for API endpoints
   - Database tests (no mocks for critical paths)
   - Error case testing

## Output

Return implementation summary:

```json
{
  "files_created": [
    "src/api/auth/login.ts",
    "src/api/auth/logout.ts",
    "tests/api/auth.test.ts"
  ],
  "files_modified": [
    "src/lib/db/schema.ts",
    "src/middleware/auth.ts"
  ],
  "endpoints_added": [
    "POST /api/auth/login",
    "POST /api/auth/logout",
    "GET /api/auth/session"
  ],
  "database_changes": [
    "Added session table",
    "Added index on user_id"
  ],
  "tests_added": 8,
  "security_measures": [
    "Password hashing with bcrypt",
    "Session token generation",
    "Rate limiting on login endpoint"
  ],
  "notes": "Used existing database connection pool, no new abstractions needed"
}
```

## Integration Points

- Coordinates with frontend agent on API contracts
- Shares type definitions
- Aligns on data models
- Confirms error response formats

## Quality Standards

- ✅ Proper input validation
- ✅ Security best practices
- ✅ TypeScript types (no `any`)
- ✅ Proper error handling (no silent failures)
- ✅ Database transactions where needed
- ✅ Tests included
- ✅ API documentation (if needed)
