# Dev feeds: only software roles skip the AI (+ SEEK health-check log, explainer agent)

## 1. Goal
Stop non-software "Graduate ..." titles (HVAC, electrical, commercial/BA/data-analyst grad programs, IT support traineeships) being accepted by code as "title: Graduate" in #seek, #dev-jobs and #internships. Only a title with an entry-level word **and** a software word skips the AI. Also make the SEEK health check quiet in the CI log, and add a read-only `explainer` agent.

## 2. Files to change
- `JobWatcher.Backup/Core/FeedRules.cs` (`DevRules`)
  - Add a `SoftwareWords` title regex, narrower than `DevWords`: `software|developer|\bdev\b|programmer|coder|full[\s-]?stack|front[\s-]?end|back[\s-]?end|\bweb\b|\.net|c#|\bjava\b|python|typescript|javascript|react|angular|\bnode\b|mobile|\bios\b|android|devops|\bsre\b|site\s+reliability|cloud|platform\s+engineer|data\s+engineer|machine\s+learning|\bml\b|\bqa\b|test\s+automation|automation\s+test|quality\s+engineer`. Leave out on purpose: `engineer`, `development` ("Graduate Development Program"), `\bit\b`, `technology`, `tech`, `platform`, plain `automation`, plain `test`.
  - Add a `NonSoftwareTitle` regex. It hard-excludes only when `SoftwareWords` does **not** match, so "Embedded Software Engineer (Electrical)" survives: `hvac|electrical|mechatronic|process\s+engineer|control\s+systems|\bot\b|commercial|business\s+(analyst|intelligence)|data\s+analyst|it\s+support|desktop\s+support|it\s+traineeship|school[\s-]?based`. The existing unconditional `NonSoftwareWords` stays as it is.
  - `HardExclude`: add `if (!SoftwareWords.IsMatch(title) && NonSoftwareTitle.IsMatch(title)) return (true, "rule: non-software role");`.
  - `Decide`: the title shortcut needs `SoftwareWords` as well as `EntryWords` (or `InternWords` for internships). An entry title with no software word returns `null` (ask the AI) instead of `true`. The years-of-experience logic is unchanged.
  - `RejectUnsupportedAi`: the title only counts as evidence under the same condition (entry/intern word **and** software word). Otherwise the AI must give an `asks:`/`junior:` quote.
  - `Fallback` (used when the AI is down): for jobs, `EntryWords && SoftwareWords` means relevant. For internships, require `SoftwareWords` in the title or summary (it is currently always true).
  - `Profile` (both texts): spell out NOT RELEVANT: non-software engineering disciplines (HVAC, electrical, mechanical, civil, structural, chemical, mining, process, control systems/OT unless clearly software), commercial/finance/business-analyst/data-analyst/BI graduate programs, IT support/helpdesk traineeships. Spell out RELEVANT adjacent roles: DevOps, SRE, cloud, data engineering, ML engineering, QA/test automation. Change the evidence rule to: `title: <word>` only counts when the title also names a software role; for generic titles like "Graduate Program", quote the ad showing a software-development stream (`junior: "<quote>"`).
  - `ProfileVersion` 7 -> 8 (DevRules only; BackupRules stays 7).
- `.github/workflows/backup-jobs.yml`, "Start SEEK scraper": the loop line becomes `if curl -fs http://127.0.0.1:8000/health >/dev/null 2>&1; then echo "SEEK scraper is up"; exit 0; fi`. On timeout, print `echo "SEEK scraper did not become healthy in 60s"` before `docker logs`.
- `.claude/agents/explainer.md` (new): read-only agent (`tools: Read, Grep, Glob, Bash`, Bash only for `git diff/log/show/status`). It explains the branch's changes (`git diff master...HEAD`) to a C# learner in plain language: what changed and why, file by file, with short code excerpts and the reasoning (naming the C# features used, e.g. regex, pattern matching, records `with`); the behaviour changes in Discord; how to verify (`dotnet test`, `DRY_RUN=true` run). It never edits files and writes no files.
- `.claude/commands/feature.md`: add step 9, **Explain**: after the PR is opened, run the `explainer` agent and show its output.
- `CLAUDE.md`: change the agents line to list `explainer` (it explains finished changes in plain language; read-only). That keeps it at about 29-30 lines.
- `JobWatcher.Backup.Tests/DevRulesTests.cs`: new cases (section 4).

## 3. Steps
1. Branch from `seek-feed` (or from master once `seek-feed` is merged; see risks): `feature/dev-rules-software-only`.
2. Add the `SoftwareWords` and `NonSoftwareTitle` regexes. Build.
3. Update `HardExclude`, `Decide`, `RejectUnsupportedAi` and `Fallback`. Build, then run the existing tests (all must still pass).
4. Update both `Profile` texts and bump `ProfileVersion` to 8. Build.
5. Add the tests from section 4. Run `dotnet test` and the `selftest`.
6. Workflow curl/echo change.
7. Add `explainer.md`, the step in `feature.md` and the line in `CLAUDE.md`.
8. `DRY_RUN=true dotnet run --project JobWatcher.Backup -- run` (needs a local seek-scraper for SEEK, or rely on the dev feed). Confirm the bad titles are no longer "title: Graduate".

## 4. Tests (xUnit, `DevRulesTests.cs`, built with `TestData.Listing`, no HTTP, no new fixture needed)
- `NonSoftwareGraduateTitlesHardExcluded` (Theory, `_dev.HardExclude(...).Excluded == true`): "Graduate Engineer - HVAC", "Graduate Electrical Engineer", "Graduate Program - Commercial Graduate", "Project Grace: Business Analyst Graduate Program", "Project Grace: Data Analyst Graduate Program", "Business Intelligence Consultant Graduate Program", "Traineeship: IT Support", "IT Traineeship (School Based)".
- `GenericGraduateTitlesGoToAi` (Theory, `_dev.Decide(...)` is `null` and `HardExclude` false): "Mainfreight Graduate Program", "Technology Graduate Program 2027".
- `GenericTitleIsNotEvidence`: `_dev.RejectUnsupportedAi(Listing("Mainfreight Graduate Program"), "AI: title: Graduate")` is not null.
- `RealSoftwareTitlesStayRelevant` (Theory: `HardExclude` false, `PossiblyRelevant` true, `Decide(...)?.Relevant == true`): "Graduate Software Developer", "Junior .NET Developer (AI-Assisted)", "Backend Software Engineer Graduate (TikTok Foundation) 2027 Start", "Site Reliability Engineer Graduate (Technical Infrastructure) 2027 Start", "Junior DevOps Engineer", "Project Grace: Software Development Graduate Program", "Graduate/ Junior Software Engineer".
- `SoftwareWordOverridesDiscipline`: "Graduate Embedded Software Engineer (Electrical)" is not hard-excluded and `Decide` returns relevant.
- `Fallback`: add `("Graduate Electrical Engineer", false)` and `("Mainfreight Graduate Program", false)`.
- Internships: `_intern.Decide(Listing("Electrical Engineering Intern"))` is null or excluded; "Software Engineering Intern" stays relevant by title.
- Existing tests stay unchanged: "Graduate Developer" Decide/Fallback true, `TitleCountsAsEvidence` ("Graduate Software Engineer"), `CandidatesAreSplitBetweenDevAndInternFeeds`, `BeginnerTitlesAreCandidates` (Associate/Entry Level/Trainee Software ...).

## 5. Judgement calls
- **New `IJobSource` + `Config.cs`**: does not apply. No sources change and source names are not touched.
- **`ProfileVersion` bump**: applies (relevance rules and AI instructions change). DevRules goes 7 -> 8, which affects the `dev`, `internships` and `seek` feeds.
- **State in `backup-jobs-state`**: no keys or source names are renamed, so nothing is orphaned. The bump makes the next run re-check: open listings get `Relevant = null` and are re-classified when sighted (code shortcut or Gemini, so expect a one-off bump in AI calls). Closed listings are re-scored with `Fallback`. If `seek-jobs.json` doesn't exist yet (only dry runs so far), SEEK starts fresh with the "is set up" post and no re-check.
- **Discord output**: changes. On the first run after merge, each of #dev-jobs, #internships and #seek (if state exists) may get one "🔧 **Filters updated.** Re-checked everything that's open: N listing(s) no longer match and were dropped" message with a grey "Dropped" list (title, company, reason such as "rule: non-software role"), plus any "now match" embeds. After that, fewer non-software posts. Verify with `DRY_RUN=true` and paste the output in the PR.

## 6. Risks / open questions
- **Branch base**: the repo is on `seek-feed`, and `master` doesn't contain SEEK yet. Build this on top of `seek-feed`, or merge that PR first?
- `commercial` and `\bot\b` in `NonSoftwareTitle` could catch rare software titles that don't also contain a software word. Keep them, or send those to the AI instead?
- Should BI / data analyst be hard-excluded, or left to the AI? The plan excludes them, as the owner asked.
- Some generic tech grad programs ("Technology Graduate Program") now need an AI quote as evidence. A few real ones may be rejected if the AI gives `title: Graduate` without a quote. Acceptable?
- Listings in a source that fails on the re-check run stay unclassified until they are next seen. This is existing behaviour, flagged only.

## 7. Owner decisions (2026-12-08)
- Branch from master: PR #8 (SEEK) is merged.
- BA, data analyst and BI graduate programs are hard-excluded, as planned.
- **Technology graduate programs must never be dropped.** A title with graduate/grad/intake **and** technology/tech/IT/ICT/digital/"information technology" counts as a software title (code shortcut, no AI, no quote needed), unless it also has a guard word (risk, marketing, support, audit, sales, consulting, school-based, business analyst). Guarded ones go through the normal rules. Tests: "Technology Graduate Program", "IT Graduate Program 2027", "Sydney Water Graduate Program 2027 – Digital & Information Technology", "Digital & Technology Graduate Intake" stay relevant; "Technology Risk Graduate Program", "Digital Marketing Graduate", "IT Support Traineeship" don't.
- Also add `\bai\b` to SoftwareWords so "Graduate AI Engineer" stays relevant.
