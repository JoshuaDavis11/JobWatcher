# JobWatcher

Personal job alerts for Sydney. A small .NET console app checks employer careers sites, job boards and SEEK
once a day, filters out anything that isn't a fit, and posts what's new to Discord. It runs free on GitHub
Actions, so no PC needs to be on.

## Feeds

Each feed posts to its own Discord channel and only runs once its webhook secret is set.

| Channel | What it posts |
|---|---|
| `#backup-jobs` | Entry-level IT-side data centre, network and Sydney Trains telecoms roles |
| `#dev-jobs` | Graduate / junior software developer and engineer roles (incl. tech graduate programs) |
| `#internships` | Software / dev internships and vacation programs |
| `#seek` | Junior / graduate software roles from SEEK |

## What you'll see

- **Daily (~8:17am Sydney):** only listings that are 🆕 new, 🔁 reopened or 🔁 reposted. Nothing new means no message.
- **Sunday (~6:13pm Sydney):** a weekly summary per feed: new this week, closing soon, still open, closed,
  and any sites that couldn't be checked.
- **When the rules change:** open listings are re-checked once, and anything that no longer fits is listed in a
  "Filters updated" post.

**Why the odd times?** On purpose. GitHub's scheduler is busiest exactly on the hour, which is when scheduled runs
are most often delayed or dropped, so the runs sit at :17 and :13 instead. The schedule is in UTC, so in winter
(AEST) both runs happen an hour earlier (~7:17am and ~5:13pm). Times are set in the `cron:` lines of
[`backup-jobs.yml`](.github/workflows/backup-jobs.yml).

## How it works

```mermaid
flowchart TD
    GA["GitHub Actions<br/>daily run, Sunday digest"] --> FETCH["Fetch each source once<br/>Program.cs, Config.cs"]
    SRC["Job sources<br/>careers APIs, job boards"] --> FETCH
    SEEK["SEEK scraper<br/>Docker, no secrets"] --> FETCH
    FETCH --> FEEDS
    subgraph FEEDS["One FeedRunner per feed (FeedRunner.cs + FeedRules.cs)"]
        direction LR
        F1[backup]
        F2[dev]
        F3[internships]
        F4[seek]
    end
    FEEDS <--> AI["Gemini AI<br/>relevant, and why"]
    FEEDS <--> STATE["backup-jobs-state branch<br/>one JSON file per feed"]
    FEEDS --> DISCORD["Discord<br/>one channel per feed"]
```

How a single job moves through a feed, and every place it can drop out, is shown in the
[detailed README](JobWatcher.Backup/README.md#a-jobs-path-through-a-feed).

1. **Fetch:** each source is searched once (careers APIs like Workday, Greenhouse, Lever, Ashby, amazon.jobs,
   Oracle, TfNSW, plus SEEK via a self-hosted [seek-scraper](https://github.com/omkarcloud/seek-scraper) in Docker).
2. **Filter:** location and keyword rules drop the obvious misses, then Google Gemini judges the rest.
   If Gemini is unavailable, stricter keyword rules take over.
3. **Remember:** each feed's memory is a JSON file on the `backup-jobs-state` branch, so the same job is never posted
   twice. A listing only counts as closed after it's missing for 2 runs in a row.

GitHub occasionally drops a scheduled run during its own outages. Nothing is lost: the next run picks up
everything still listed. To catch up straight away: **Actions → Job watcher → Run workflow** (`mode = run`).

## Repo layout

| Path | What's there |
|---|---|
| [`JobWatcher.Backup/`](JobWatcher.Backup/) | The app: sources, filters, AI check, state, Discord. **[Detailed README](JobWatcher.Backup/README.md)** (setup, secrets, adding employers) |
| [`JobWatcher.Backup.Tests/`](JobWatcher.Backup.Tests/) | xUnit tests, offline only (saved JSON fixtures, no live HTTP) |
| [`.github/workflows/backup-jobs.yml`](.github/workflows/backup-jobs.yml) | Daily run, Sunday digest, and checks + dry run on pull requests |
| [`CLAUDE.md`](CLAUDE.md), [`.claude/`](.claude/) | Instructions and agents for working on the repo with Claude Code |

## Run it locally

Requires the .NET SDK pinned in `global.json`.

```bash
dotnet build                                            # warnings are errors
dotnet test
dotnet run --project JobWatcher.Backup -- selftest      # quick smoke check
DRY_RUN=true dotnet run --project JobWatcher.Backup -- run   # real fetches, prints posts, saves nothing
```

PowerShell: `$env:DRY_RUN='true'; dotnet run --project JobWatcher.Backup -- run`

`DRY_RUN=true` never posts to Discord and never saves state, so it's always safe to try.
