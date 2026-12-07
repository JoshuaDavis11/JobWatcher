---
description: Parallel review of all of JobWatcher.Backup, merged into one ranked list
---

Review the whole of JobWatcher.Backup (not just a diff). Do not edit anything, and skip `JobWatcher/`.

1. Launch three `reviewer` agents **in parallel**, each told to review the files themselves instead of a diff, and to report MUST FIX / SHOULD FIX with `file:line`:
   - A: `JobWatcher.Backup/Sources/`
   - B: `JobWatcher.Backup/Core/`
   - C: the top-level files in `JobWatcher.Backup/` (`Program.cs`, `Config.cs`, `FeedRunner.cs`, `Digest.cs`, `AiDiagnostics.cs`, `SelfTest.cs`) plus `.github/workflows/backup-jobs.yml`
2. Merge the results into **one list ranked by severity** (MUST FIX first, then by impact on the scheduled run). Remove duplicates, and drop anything you can't confirm by reading the code.
3. For each issue, add a **Prevent** column saying whether it could become:
   - an **analyzer rule** (a `BannedSymbols.txt` entry, or an `.editorconfig` severity for an existing CA/IDE rule; name it),
   - a **test** (name the test class and the fixture it would need), or
   - neither (judgement only).
4. End with the top three things to fix first.
