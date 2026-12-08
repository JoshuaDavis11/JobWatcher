# JobWatcher.Backup

> Now runs **four feeds**, each posting to its own Discord channel (see "Feeds" below). The name stayed
> `JobWatcher.Backup` because the backup-careers feed came first.

## Feeds

| Feed | Channel secret | What it posts | Sources |
|---|---|---|---|
| Backup careers | `DISCORD_WEBHOOK_URL` | IT-side data centre / network / Sydney Trains telecoms roles | AWS, Oracle, TfNSW, NEXTDC, CDC, Datacom, Equinix |
| Dev jobs | `DISCORD_WEBHOOK_DEV` | Graduate / junior software dev roles (any stack; C#/.NET tagged) | Adzuna, Jooble, Greenhouse/Lever/Ashby boards of ~120 tech companies, AWS, TfNSW, Oracle, Datacom, NEXTDC, Equinix |
| Internships | `DISCORD_WEBHOOK_INTERNSHIPS` | Software / dev internships and vacation programs | same as dev jobs |
| SEEK | `DISCORD_WEBHOOK_SEEK` | Junior / graduate / associate / entry-level software developer and engineer roles (same rules as dev jobs) | SEEK, via a self-hosted [omkarcloud/seek-scraper](https://github.com/omkarcloud/seek-scraper) |

A feed only runs once its webhook secret is set. Location for the dev feeds: Greater Sydney within ~1 hour of
Voyager Point, or fully remote in Australia. The same job found via two sources (e.g. Adzuna and the company's
board) is posted once.

Optional source keys (feeds work without them, with less coverage):
- `ADZUNA_APP_ID` / `ADZUNA_APP_KEY`: <https://developer.adzuna.com> (Australian index). Note: as of Dec 2026 new keys only get 25 test calls and real use needs a paid plan, so this is off unless you choose to pay.
- `JOOBLE_API_KEY`: free on request at <https://jooble.org/api/about>

**SEEK:** SEEK's terms prohibit automated collection. The owner chose to accept that for low-volume personal alerts.
The workflow builds omkarcloud/seek-scraper at a pinned commit and runs it in a Docker container with no secrets,
then the `SEEK` source searches it (one page per search, once a day). If SEEK blocks it, the source shows up as
failing in the weekly summary. To run it locally: start the scraper (`python run.py` in its repo) and set
`SEEK_API_URL=http://localhost:8000`.

---


A small console app that watches employers' careers sites for **backup-career** roles and posts them to Discord:

- **IT-side** entry-level / trainee roles in Sydney: data centre IT technicians, remote hands, server and network setup,
  cabling, junior infrastructure, and hands-on (not phone-based) IT support (AWS, Oracle, NEXTDC, Equinix, CDC, Datacom)
- Sydney Trains / Transport for NSW Telecommunications / OT apprenticeships and traineeships

Not wanted (filtered out): data centre **facilities** roles (power, cooling, HVAC, electrical, mechanical; e.g.
"Engineering Operations", "Critical Environment"), other trades, phone helpdesks, physical security, logistics,
software developer and senior roles. The rules live in `Core/GeminiClassifier.cs` (AI) and `Core/Filters.cs`
(keyword fallback). When you change the AI rules, bump `ProfileVersion` and the next run re-checks every open listing.

It runs on **GitHub Actions** (free), so it doesn't need your PC on. 

## What gets posted

| When | What |
|---|---|
| Daily (~8:17am Sydney) | Only listings that are **🆕 new**, **🔁 reopened** (same job came back after closing) or **🔁 reposted** (new job id, same employer + similar title, e.g. a new AWS trainee round). Nothing new = no message. |
| Sunday (~6:13pm Sydney) | Weekly summary: new this week, reopened/reposted, closing within 14 days, everything still open, closed this week, and any sites that couldn't be checked. |
| First run | One "set up" message listing everything relevant that's open right now. |
| A site breaks 3 runs in a row | A warning, so a broken site never silently looks like "nothing open". |

## How it decides what's relevant

1. **Broad searches** on each site, using several spellings ("datacenter", "data center", "data centre") and role words.
2. **Location filter**: Sydney and the suburbs where data centres and depots are (Horsley Park, Eastern Creek, North Ryde…), plus national "Australia" programs.
3. **AI check** (Google Gemini, free tier): decides whether a role is genuinely entry-level and a fit, which handles odd titles.
   If the key is missing or the call fails, it falls back to **keyword rules** (trainee/apprentice/data centre titles, excluding senior/lead roles).
4. **Memory**: every listing's status is remembered on the `backup-jobs-state` branch, so you're never told about the same open job twice.
   A listing only counts as closed after it's been missing for **2 runs in a row**, and a site that fails to load can never mark its jobs closed.

## A job's path through a feed

Every listing goes down the left side. The boxes on the right are where it can drop out, and why.
Code: `FeedRunner.RunAsync` (order of steps) and `Core/FeedRules.cs` (the rules for each feed).

```mermaid
flowchart TD
    S1["1. Fetched<br/>from a careers site or board"] --> S2["2. Cheap filters<br/>location, role words, seniority"]
    S2 --> S3["3. Tracker<br/>already decided before?"]
    S3 --> S4["4. Code shortcut<br/>clear-cut title decided by code"]
    S4 --> S5["5. Gemini AI<br/>relevant? keyword rules if down"]
    S5 --> S6["6. Safety checks<br/>senior title? level proven?"]
    S6 --> S7["7. Diff against memory<br/>new, reopened or reposted?"]
    S7 --> S8["8. Posted to Discord<br/>state saved to the branch"]

    S2 -. fails .-> X1["Dropped, not saved<br/>rechecked every run"]
    S3 -. yes .-> X2["Reuses the old decision"]
    S4 -. clear yes / no .-> X3["No AI call needed"]
    X2 -.-> S7
    X3 -.-> S7
    S5 -. AI says no .-> X4["Saved as not relevant<br/>never posted"]
    S6 -. fails .-> X4
    S7 -. no change .-> X5["No post today"]
```

Example: *Graduate Software Engineer – Canva, Sydney* in the dev feed.

1. **Fetched** from Canva's SmartRecruiters board.
2. **Cheap filters** pass: Sydney, "software engineer", no senior or facilities words. *Senior Developer – Melbourne*
   would be dropped here and never saved, so a rule change takes effect on the very next run.
3. **Tracker:** first sighting, so it needs a decision. A job seen yesterday reuses yesterday's decision (no repeat AI call).
4. **Code shortcut:** the title has a software word *and* a level word, so code marks it relevant and skips the AI.
   A vaguer title like *Graduate Program – Information Systems* goes on to Gemini.
5. **Gemini** reads the ad and answers "relevant, because…". If it's unavailable, stricter keyword rules decide.
6. **Safety checks** only re-check a "yes": senior titles are still blocked (*Graduate Manager*), and the title or ad
   must prove the level. Whether it's a software role is the AI's call.
7. **Diff:** new, reopened (back after closing) or reposted (new id, same role)? Already posted and still open = no post.
8. **Posted** to `#dev-jobs` and saved to `dev-jobs.json` on the state branch. Missing for 2 runs in a row = closed.

Why the exits work this way: cheap rejections aren't saved (instant to redo, keeps memory small). AI decisions are
saved because they're slow and use API quota. Memory survives between runs, so nothing is posted twice.

## Setup (one-off)

1. **Discord webhook**: in your server, create a `#backup-jobs` channel → Edit Channel → Integrations → Webhooks → New Webhook → Copy URL.
2. **Gemini API key (free)**: go to <https://aistudio.google.com>, then Get API key → Create API key. No card needed.
3. **Add both as GitHub secrets**: repo → Settings → Secrets and variables → Actions → New repository secret:
   - `DISCORD_WEBHOOK_URL`: the webhook URL
   - `GEMINI_API_KEY`: the Gemini key
   - *(optional)* under the **Variables** tab, `GEMINI_MODEL` to pin a specific model (default `gemini-flash-lite-latest`; the non-Lite model was very slow/hanging on the free tier in testing).
4. **The workflow must be on `master`** (it is): GitHub only runs scheduled workflows from the default branch.
5. **Test it**: repo → Actions → *Job watcher* → Run workflow:
   - `mode = run`, `dry_run = true` → prints what it *would* post (check the logs).
   - Then `mode = run`, `dry_run = false` → posts the first "set up" message and saves state.
   - `mode = digest` → posts a weekly summary on demand.

## Running locally

```bash
cd JobWatcher.Backup
dotnet run -- selftest                     # offline tests of the tracking logic
DRY_RUN=true dotnet run -- run             # fetch everything, print instead of posting
```

## Adding or removing employers

Edit `Config.cs`. Supported site types: amazon.jobs, Oracle HCM, SuccessFactors RSS (TfNSW), SmartRecruiters,
Workable and Workday. Many employers use one of the last three, so adding one is usually a single line.

SEEK searches are in `Config.cs` (`SeekSearches`).
