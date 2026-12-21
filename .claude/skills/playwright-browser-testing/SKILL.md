---
name: playwright-browser-testing
description: "Execute browser automation with Playwright MCP for UI verification. Navigate pages, take snapshots, test interactions, and capture screenshots. Use when: need to verify UI changes visually, test user interactions, or validate page functionality in real browser."
---

# Playwright Browser Testing Skill

Execute browser automation for UI verification using Playwright MCP tools. Optimized for efficiency with concise workflows.

## Available Tools

```javascript
// Navigate to a URL
playwright_browser_navigate({ url: "http://localhost:3000" })

// Take a snapshot of current page state
playwright_browser_snapshot()

// Click on an element
playwright_browser_click({ selector: "#button-id" })

// Fill a form field
playwright_browser_fill_form({ selector: "#input-id", value: "test value" })

// Take a screenshot
playwright_browser_take_screenshot({ name: "homepage" })

// Evaluate JavaScript on page
playwright_browser_evaluate({ expression: "document.title" })

// Wait for element
playwright_browser_wait_for_selector({ selector: ".loading", state: "hidden" })
```

## Workflow

### Phase 1: Start Dev Server

Before browser testing, ensure the dev server is running:

```bash
cd /path/to/project
pnpm dev &
sleep 10  # Wait for server to start
```

### Phase 2: Navigate & Verify

**Homepage Verification:**
```
1. playwright_browser_navigate({ url: "http://localhost:3000" })
2. playwright_browser_snapshot()
3. playwright_browser_take_screenshot({ name: "homepage-loaded" })
```

### Phase 3: Test Interactions

**Button Click:**
```
1. Navigate to page
2. playwright_browser_click({ selector: "button.primary" })
3. Verify result
```

**Form Submission:**
```
1. Navigate to form page
2. Fill form fields
3. Submit form
4. Verify success/error message
```

**Modal/Dialog:**
```
1. Navigate to page with modal trigger
2. Click trigger button
3. Verify modal is visible
4. Interact with modal content
5. Close modal
6. Verify modal is hidden
```

## Testing Scenarios

### 1. Page Load Testing
```
- Verify page loads without errors
- Check for console errors (Error level only)
- Verify critical elements are present
- Confirm layout is correct
```

### 2. User Interaction Testing
```
- Test button clicks
- Test form submissions
- Test navigation between pages
- Test modal open/close
```

### 3. Responsive Design Testing
```
- Test on mobile viewport
- Test on tablet viewport
- Test on desktop viewport
- Verify layout adapts correctly
```

### 4. Accessibility Testing
```
- Check keyboard navigation
- Verify focus states
- Check for ARIA labels
- Verify color contrast (if visible)
```

## Example Test Session

```
User: Test the login page functionality

1. Start dev server: pnpm dev &
2. Wait for server: sleep 10

3. Navigate to login:
   playwright_browser_navigate({ url: "http://localhost:3000/login" })

4. Take snapshot and screenshot:
   playwright_browser_snapshot()
   playwright_browser_take_screenshot({ name: "login-page" })

5. Fill form:
   playwright_browser_fill_form({ selector: "#email", value: "test@example.com" })
   playwright_browser_fill_form({ selector: "#password", value: "password123" })

6. Submit form:
   playwright_browser_click({ selector: "button[type='submit']" })

7. Wait for result:
   playwright_browser_wait_for_selector({ selector: ".dashboard", state: "visible" })

Results:
- Page loaded: ✅
- Form fields present: ✅
- Submission successful: ✅
```

## Error Handling

**Server Not Running:**
```
Error: Navigation failed
Fix: Run `pnpm dev` first
```

**Element Not Found:**
```
Error: Selector not found
Fix: Verify selector is correct
Check: Take snapshot to see current page state
```

**Console Errors:**
```
- Check playwright_browser_snapshot for errors
- Errors level: Block the test
- Warnings level: Document but continue
```

## Integration with Workflow

This skill integrates with:

**Orchestrator/Jira Workflow:**
- Use after implementation
- Verify acceptance criteria
- Document visual changes

**Code Review:**
- Visual verification of changes

**PR Testing:**
- Final visual check before merge

## Token-Saving Tips

1. **Batch operations**: Take snapshot + screenshot in sequence
2. **Reuse navigation**: Navigate once, test multiple interactions
3. **Skip redundant waits**: Only wait for elements that need it
4. **Use snapshots over screenshots**: Snapshots use less bandwidth

## Best Practices

1. **Always wait for page load** before interacting
2. **Take snapshots** to verify current state
3. **Take screenshots** for visual evidence
4. **Check for console errors** - Error level only
5. **Use specific selectors** - Avoid generic selectors
6. **Test in headless mode** for CI/CD pipelines

## Output Format

```json
{
  "test_type": "e2e | visual | interaction",
  "url_tested": "http://localhost:3000/page",
  "results": {
    "page_loaded": true,
    "elements_found": ["button", "form", "modal"],
    "interactions_worked": ["click", "submit"],
    "console_errors": []
  },
  "screenshots": ["screenshots/page-initial.png"],
  "status": "pass | fail"
}
```

## Common Test Cases

### Navigation Tests
- Homepage loads
- Menu navigation works

### Form Tests
- Form validation works
- Submit button disabled until valid

### Component Tests
- Modals open/close
- Dropdowns work

### Data Display Tests
- Data loads asynchronously
- Loading states show
- Error states display correctly