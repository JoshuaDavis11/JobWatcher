using JobWatcher.Backup.Core;
using JobWatcher.Backup.Sources;

namespace JobWatcher.Backup;

/// <summary>One Discord channel: its sources, relevance rules, memory file and webhook.</summary>
public sealed record FeedDefinition(
    string Key,              // short id, used in logs
    string DisplayName,      // used in Discord posts
    string WebhookEnv,       // env var / GitHub secret holding the channel webhook
    string StateFile,        // memory file name (in the state folder); never rename once in use
    IReadOnlyList<string> SourceNames,
    IFeedRules Rules,
    bool Paused = false);    // true = never fetched, posted or summarised; its memory file is kept

/// <summary>
/// Which sites to watch and what to search for. Edit this file to add/remove employers or feeds.
/// Searches are deliberately broad; each feed's filters + AI decide relevance.
/// </summary>
public static class Config
{
    // ---------------- Sources (shared: each is fetched once per run, even if several feeds use it) ----------------

    public static IReadOnlyList<IJobSource> Sources() =>
    [
        // Backup-career employers (unchanged)
        new AmazonJobsSource(["datacenter", "data center", "data centre", "trainee", "technician"]),
        new OracleSource("Oracle", "eeho.fa.us2.oraclecloud.com", "CX_45001", "Oracle", "https://careers.oracle.com/en/sites/jobsearch/job/",
                         ["Sydney", "Australia", "data centre technician trainee"]),
        new SuccessFactorsSource("TfNSW", "jobs.transport.nsw.gov.au", "Transport for NSW", "Sydney Trains", "NSW TrainLink"),
        new SmartRecruitersSource("NEXTDC", "NEXTDC", "NEXTDC"),
        new WorkableSource("CDC", "cdc-data-centres", "CDC Data Centres"),
        new WorkableSource("Datacom", "datacom1", "Datacom"),
        new WorkdaySource("Equinix", "equinix.wd1.myworkdayjobs.com", "equinix", "External", "Equinix",
                          ["Sydney", "Australia"]),

        // Banks
        new WorkdaySource("CommBank", "cba.wd3.myworkdayjobs.com", "cba", "CommBank_Careers", "Commonwealth Bank",
                          ["graduate", "junior", "associate engineer", "trainee", "network engineer"]),
        new OracleSource("Westpac", "ebuu.fa.ap1.oraclecloud.com", "CX", "Westpac",
                         "https://ebuu.fa.ap1.oraclecloud.com/hcmUI/CandidateExperience/en/sites/CX/job/",
                         ["graduate", "junior", "associate engineer", "trainee", "network engineer", "intern"]),
        new SuccessFactorsSource("ANZ", "careers.anz.com", "ANZ"),

        // Energy
        new SuccessFactorsSource("EnergyAustralia", "jobs.energyaustralia.com.au", "EnergyAustralia"),
        new SuccessFactorsSource("Transgrid", "careers.transgrid.com.au", "Transgrid"),

        // Wide net for dev roles + internships (official APIs; optional ones are skipped until their key is set)
        new AdzunaSource("Adzuna",
        [
            ("graduate software developer", "Sydney"), ("junior software developer", "Sydney"),
            ("graduate software engineer", "Sydney"), ("junior software engineer", "Sydney"),
            ("junior developer", "Sydney"), ("junior .net developer", "Sydney"), ("junior full stack developer", "Sydney"),
            ("junior web developer", "Sydney"), ("entry level developer", "Sydney"), ("graduate developer", "Sydney"),
            ("software engineer intern", "Sydney"), ("software developer internship", "Sydney"),
            ("technology internship", "Sydney"),
            ("remote junior developer", null), ("remote graduate software engineer", null),
        ]),
        new JoobleSource("Jooble", ["junior developer, graduate software engineer, junior software engineer", "software internship, developer intern"]),
        new AmazonJobsSource(["software development engineer", "software engineer", "graduate", "intern"], name: "AWS Dev"),
        new SuccessFactorsSource("TfNSW Dev", "jobs.transport.nsw.gov.au", "Transport for NSW", "Sydney Trains", "NSW TrainLink"),
        new AtsDirectorySource("Greenhouse", "greenhouse", TechCompanies),
        new AtsDirectorySource("Lever", "lever", TechCompanies),
        new AtsDirectorySource("Ashby", "ashby", TechCompanies),
        new SmartRecruitersSource("Canva", "Canva", "Canva", country: "au"),

        // SEEK, via the self-hosted seek-scraper API (skipped unless SEEK_API_URL is set). One page per search, daily.
        new SeekSource("SEEK", SeekSearches),
    ];

    private static readonly SeekSearch[] SeekSearches =
    [
        .. new[]
        {
            "junior software developer", "junior software engineer", "graduate software developer",
            "graduate software engineer", "associate software engineer", "associate software developer",
            "entry level software developer", "trainee software developer", "junior developer", "graduate developer",
            "junior .net developer", "junior full stack developer",
        }.Select(q => new SeekSearch(q, "All Sydney NSW")),
        new SeekSearch("junior software developer", RemoteOnly: true),
        new SeekSearch("graduate software engineer", RemoteOnly: true),
        new SeekSearch("junior software engineer", RemoteOnly: true),
    ];

    // ---------------- Feeds (Discord channels) ----------------

    // Since Dec 2026 the owner only wants core employers: banks, Sydney Trains / TfNSW, government and energy.
    // Everything else is paused, not deleted: a source only runs if a feed below names it. To resume one, add its name back.
    // Paused for dev + internships: Adzuna, Jooble, AWS Dev, Greenhouse, Lever, Ashby, Canva, Oracle, Datacom, NEXTDC, Equinix.
    // Paused for backup: AWS, Oracle, NEXTDC, CDC, Datacom, Equinix.
    private static string[] BanksAndEnergy => ["CommBank", "Westpac", "ANZ", "EnergyAustralia", "Transgrid"];
    private static readonly string[] BackupSources = ["TfNSW", .. BanksAndEnergy];
    private static readonly string[] DevSources = ["TfNSW Dev", .. BanksAndEnergy];

    /// <summary>The feeds that run.</summary>
    public static IReadOnlyList<FeedDefinition> Feeds() => AllFeeds().Where(f => !f.Paused).ToList();

    /// <summary>Every feed, including paused ones.</summary>
    public static IReadOnlyList<FeedDefinition> AllFeeds() =>
    [
        new("backup", "Backup Job Watcher", "DISCORD_WEBHOOK_URL", "backup-jobs.json",
            BackupSources, new BackupRules()),
        new("dev", "Dev Job Watcher", "DISCORD_WEBHOOK_DEV", "dev-jobs.json", DevSources, new DevRules(internships: false)),
        new("internships", "Internship Watcher", "DISCORD_WEBHOOK_INTERNSHIPS", "internships.json", DevSources, new DevRules(internships: true)),
        // Same rules as #dev-jobs (Greater Sydney or remote AU, permanent, junior), SEEK listings only.
        // Paused: SEEK answers the scraper with a Cloudflare challenge (since 16 Dec 2026). To resume, also set the
        // repo variable SEEK_ENABLED=true so the workflow starts the scraper.
        new("seek", "SEEK Job Watcher", "DISCORD_WEBHOOK_SEEK", "seek-jobs.json", ["SEEK"], new DevRules(internships: false),
            Paused: true),
    ];

    /// <summary>
    /// Sydney / Australian tech companies (and global companies with Sydney engineering offices) to check on the
    /// Greenhouse, Lever and Ashby public job-board APIs. A company only needs to be on one of them; slugs that
    /// don't exist on a given ATS are skipped quietly, so this list can be generous. Add companies freely.
    /// </summary>
    private static readonly (string Slug, string Company)[] TechCompanies =
    [
        ("atlassian", "Atlassian"), ("canva", "Canva"), ("airwallex", "Airwallex"), ("safetyculture", "SafetyCulture"),
        ("employmenthero", "Employment Hero"), ("deputy", "Deputy"), ("rokt", "Rokt"), ("xero", "Xero"), ("tyro", "Tyro"),
        ("finder", "Finder"), ("domain", "Domain"), ("siteminder", "SiteMinder"), ("nearmap", "Nearmap"),
        ("campaignmonitor", "Campaign Monitor"), ("mable", "Mable"), ("prospa", "Prospa"), ("harrisonai", "harrison.ai"),
        ("annalise", "annalise.ai"), ("relevanceai", "Relevance AI"), ("leonardoai", "Leonardo.Ai"), ("eucalyptus", "Eucalyptus"),
        ("hipages", "hipages"), ("dovetail", "Dovetail"), ("covergenius", "Cover Genius"), ("airtasker", "Airtasker"),
        ("immutable", "Immutable"), ("tiliter", "Tiliter"), ("sendle", "Sendle"), ("blinq", "Blinq"), ("rezdy", "Rezdy"),
        ("ignition", "Ignition"), ("kasada", "Kasada"), ("securecodewarrior", "Secure Code Warrior"), ("assignar", "Assignar"),
        ("stake", "Stake"), ("spaceship", "Spaceship"), ("superhero", "Superhero"), ("linktree", "Linktree"),
        ("cultureamp", "Culture Amp"), ("zeller", "Zeller"), ("judobank", "Judo Bank"), ("buildkite", "Buildkite"),
        ("go1", "Go1"), ("octopusdeploy", "Octopus Deploy"), ("humanforce", "Humanforce"), ("roller", "ROLLER"),
        ("zip", "Zip"), ("bigtincan", "Bigtincan"), ("nuix", "Nuix"), ("megaport", "Megaport"), ("lendi", "Lendi"),
        ("athena", "Athena"), ("brighte", "Brighte"), ("plenti", "Plenti"), ("shippit", "Shippit"), ("eftsure", "Eftsure"),
        ("monoova", "Monoova"), ("paytron", "Paytron"), ("mx51", "mx51"), ("swyftx", "Swyftx"), ("coinjar", "CoinJar"),
        ("btcmarkets", "BTC Markets"), ("independentreserve", "Independent Reserve"), ("mantelgroup", "Mantel Group"),
        ("versent", "Versent"), ("thoughtworks", "Thoughtworks"), ("optiver", "Optiver"), ("imc", "IMC Trading"),
        ("jumptrading", "Jump Trading"), ("akunacapital", "Akuna Capital"), ("tower", "Tower Research"),
        ("susquehanna", "Susquehanna"), ("stripe", "Stripe"), ("gitlab", "GitLab"), ("cloudflare", "Cloudflare"),
        ("datadog", "Datadog"), ("mongodb", "MongoDB"), ("elastic", "Elastic"), ("confluent", "Confluent"),
        ("hashicorp", "HashiCorp"), ("twilio", "Twilio"), ("okta", "Okta"), ("databricks", "Databricks"),
        ("palantir", "Palantir"), ("grafanalabs", "Grafana Labs"), ("sentry", "Sentry"), ("vercel", "Vercel"),
        ("figma", "Figma"), ("airbnb", "Airbnb"), ("fivetran", "Fivetran"), ("rippling", "Rippling"),
        ("pendula", "Pendula"), ("practiceignition", "Ignition"), ("simpro", "Simpro"), ("pexa", "PEXA"),
        ("hnry", "Hnry"), ("localsearch", "Localsearch"), ("flare", "Flare HR"), ("whispir", "Whispir"),
        ("iress", "Iress"), ("quantium", "Quantium"), ("appen", "Appen"), ("catapult", "Catapult"), ("vow", "Vow"),
        ("q-ctrl", "Q-CTRL"), ("morsemicro", "Morse Micro"), ("propelleraero", "Propeller Aero"), ("silexica", "Silexica"),
        ("heidihealth", "Heidi Health"), ("lyrebirdhealth", "Lyrebird Health"), ("simplyai", "Simply"),
    ];
}
