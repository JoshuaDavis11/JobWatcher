# JobWatcher.Backup

A small console app that watches employers' careers sites for **backup-career** roles and posts them to Discord:

- **IT-side** entry-level / trainee roles in Sydney: data centre IT technicians, remote hands, server and network setup,
  cabling, junior infrastructure, and hands-on (not phone-based) IT support (AWS, Oracle, NEXTDC, Equinix, CDC, Datacom)
- Sydney Trains / Transport for NSW Telecommunications / OT apprenticeships and traineeships

Not wanted (filtered out): data centre **facilities** roles (power, cooling, HVAC, electrical, mechanical; e.g.
"Engineering Operations", "Critical Environment"), other trades, phone helpdesks, physical security, logistics,
software developer and senior roles. The rules live in `Core/GeminiClassifier.cs` (AI) and `Core/Filters.cs`
(keyword fallback). When you change the AI rules, bump `ProfileVersion` and the next run re-checks every open listing.

It runs on **GitHub Actions** (free), so it doesn't need your PC on. It is separate from the main `JobWatcher`
worker project and doesn't touch it.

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

## Setup (one-off)

1. **Discord webhook**: in your server, create a `#backup-jobs` channel → Edit Channel → Integrations → Webhooks → New Webhook → Copy URL.
2. **Gemini API key (free)**: go to <https://aistudio.google.com>, then Get API key → Create API key. No card needed.
3. **Add both as GitHub secrets**: repo → Settings → Secrets and variables → Actions → New repository secret:
   - `DISCORD_WEBHOOK_URL`: the webhook URL
   - `GEMINI_API_KEY`: the Gemini key
   - *(optional)* under the **Variables** tab, `GEMINI_MODEL` to pin a specific model (default `gemini-flash-lite-latest`; the non-Lite model was very slow/hanging on the free tier in testing).
4. **Merge this branch into `master`.** GitHub only runs scheduled workflows from the default branch.
5. **Test it**: repo → Actions → *Backup job watcher* → Run workflow:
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

**SEEK is intentionally not included** because its terms prohibit scraping. Use SEEK's own saved-search email alerts instead.
