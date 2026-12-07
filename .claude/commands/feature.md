---
description: Plan, implement, test, review and open a PR for a JobWatcher.Backup feature
argument-hint: <what you want built>
---

Feature request: $ARGUMENTS

Follow these steps in order.

1. **Branch**: if on `master`, create `feature/<short-slug>` from an up-to-date master.
2. **Plan**: run the `planner` agent with the request. Show me the plan path and summary.
3. **Wait for my approval.** Stop here and do nothing else until I approve or change the plan.
4. **Implement** the approved plan in `JobWatcher.Backup/`, following CLAUDE.md (IJobSource, ProfileVersion bump, state branch, DRY_RUN). Keep `dotnet build` clean as you go.
5. **Test**: run the `tester` agent. If it reports a production bug, fix the production code yourself (not the test), then run the tester again.
6. **Review**: run the `reviewer` agent on `git diff master...HEAD`.
7. **Fix every MUST FIX** item, then run the reviewer again until it reports `No MUST FIX issues.` List SHOULD FIX items for me rather than silently skipping them.
8. **Open a PR**: commit, push the branch (never master) and run `gh pr create` with a summary, test results, any `ProfileVersion` bump, and the remaining SHOULD FIX items. If the change affects Discord output, include the relevant `DRY_RUN=true` output.
9. **Explain**: run the `explainer` agent on the branch and show me its explanation in full.
