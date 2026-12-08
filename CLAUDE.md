# JobWatcher

## Projects
- `JobWatcher.Backup/`: console app run by `.github/workflows/backup-jobs.yml` (daily + Sunday digest). Fetches job sources, filters (keyword rules + Gemini), tracks state and posts to Discord. Four feeds: backup careers, dev jobs, internships, SEEK.
- `JobWatcher.Backup.Tests/`: xUnit tests for Backup. Offline only.

## Commands (run from repo root)
- Build: `dotnet build` (whole solution; warnings are errors)
- Test: `dotnet test`
- Smoke check used by CI: `dotnet run --project JobWatcher.Backup -- selftest`
- Dry run (real fetches, prints posts, saves nothing): `DRY_RUN=true dotnet run --project JobWatcher.Backup -- run`
  (PowerShell: `$env:DRY_RUN='true'; dotnet run --project JobWatcher.Backup -- run`)

## Rules that need judgement
- **New sources implement `IJobSource`** (`Sources/`) and are registered in `Config.cs`. `Name` goes into state keys: never rename one in use.
- **Bump `ProfileVersion`** in `Core/FeedRules.cs` whenever AI instructions or relevance rules change (`GeminiClassifier.cs`, `FeedRules.cs`, `Filters.cs`); that triggers a re-check of open listings.
- **Keep the diagrams current** (`docs/diagrams/*.svg`, light + dark versions of each: architecture in `README.md`, a job's path in `JobWatcher.Backup/README.md`). Update them when a pipeline step, feed or service changes.
- **State lives on the `backup-jobs-state` branch**, written only by the workflow. Never commit state JSON to master or edit that branch by hand.
- **Never post to real Discord webhooks when testing.** Use `DRY_RUN=true`. Don't put webhook URLs or API keys in code, tests or logs.
- **Tests never make live HTTP calls.** Use `Fixtures/*.json` with `FixtureHandler`. Add new cases to the test project, not `SelfTest.cs`.
- Banned APIs are in `BannedSymbols.txt` (e.g. `DateTime.Now`, `.Result`). Don't suppress RS0030; fix the code or add a reasoned ban.
- Keep Backup free of NuGet dependencies (base library only).
- The SDK is pinned in `global.json` (CI uses it too). Bump it only on its own PR and fix any new analyzer errors there.
- **SEEK** comes from omkarcloud/seek-scraper, run in Docker by the workflow at a pinned commit (`SEEK_SCRAPER_SHA`). Read the new code before bumping it; never give it secrets. Keep SEEK traffic low (one page per search, daily).
- Work on a branch and open a PR; never push to master.

## Workflow
- `/feature <idea>`: plan → approval → implement → test → review → PR. `/review-all`: whole-codebase review.
- Agents in `.claude/agents/`: `planner` (writes `docs/plans/`), `reviewer`, `tester`, `explainer` (walks the owner through finished changes in plain language; read-only).
- A Stop hook runs build + tests when Backup files change; fix failures before finishing.
