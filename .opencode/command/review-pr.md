---
description: "Review any PR (own or teammates') against the project rules/conventions. Usage: /review-pr <PR number or URL> [full]. Fetch the PR diff via gh and run the convention-reviewer agent (plus code-reviewer, silent-failure-hunter; add 'full' to also run security-review, type-design-analyzer, pr-test-analyzer, comment-analyzer)."
agent: build
---

# PR Convention Review

Review the given PR against the CAPSTONE_FE rules (`CAPSTONE_FE/rules/` 01–08, or `rules/` when running inside `CAPSTONE_FE`).

## PR to review

$ARGUMENTS

## Steps

1. **Resolve the PR** — accept a PR number, a `owner/repo#123` ref, or a full URL. If only a number is given, detect the repo from the current directory (git remote). Confirm the PR exists with:
   ```
   gh pr view <ref> --json number,title,author,baseRefName,headRefName,additions,deletions,url,body
   ```

2. **Get the full diff**:
   ```
   gh pr diff <ref>
   ```
   Save it for the review agents. If the diff is huge (>2000 lines), split by concern and review in batches — never skip files.

3. **Identify the repo** — the PR should target `CAPSTONE_FE` (or the future `CAPSTONE_BE`). If the PR targets a repo outside this workspace, note that the workspace rules may not apply and report based on the repo's own rules if accessible; otherwise still check general conventions.

4. **Spawn the review agents in parallel** (single message, using the task tool):

   Always:
    - `convention-reviewer` — full rules/conventions compliance (CAPSTONE_FE/rules/ 01–08)
   - `code-reviewer` — bugs, quality, guidelines
   - `silent-failure-hunter` — error handling, failure modes

   With the `full` keyword, also:
   - `security-review` — always in full mode (PRs touch auth/data)
   - `type-design-analyzer` — TS type safety
   - `pr-test-analyzer` — test coverage
   - `comment-analyzer` — comment accuracy

   Pass each agent: the diff (or file list + repo) and the rules path (`CAPSTONE_FE/rules/` from workspace root, `rules/` from inside the repo).

5. **Synthesize** — merge all findings into one report:

   ```
   # PR Review: <title> (#<n>)
   Author: <author> | Base: <base> → Head: <head> | +a −d

   ## Convention compliance (convention-reviewer)
   - Violations with rule refs + file:line + fix

   ## Code quality (code-reviewer)
   - Critical/High/Medium/Low findings

   ## Error handling (silent-failure-hunter)
   - Findings

   ## [full mode] Security / Types / Tests / Comments

   ## Verdict
   - ✅ Approve / 🔴 Changes requested / 🟡 Approve with comments
   ```

6. **Post the review** — offer to post it with `gh pr review <ref> --comment --body <report>` (or `--approve`/`--request-changes` only when asked). NEVER post or change PR status without the user's explicit confirmation — this may be a teammate's PR.

## Notes

- Convention violations in legacy code are acceptable (rules apply to new code only); call out only violations introduced by this PR.
- Be respectful and constructive — the target audience is the PR author.
