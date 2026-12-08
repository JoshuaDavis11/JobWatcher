using System.Text.RegularExpressions;

namespace JobWatcher.Backup.Core;

/// <summary>Everything that differs between feeds' relevance decisions.</summary>
public interface IFeedRules
{
    /// <summary>Bump when Profile or rules change: the next run re-checks every open listing once.</summary>
    int ProfileVersion { get; }

    /// <summary>Instructions for the AI relevance check.</summary>
    string Profile { get; }

    LocationVerdict Location(JobListing job);
    bool PossiblyRelevant(JobListing job);

    /// <summary>Used when the AI check is unavailable.</summary>
    (bool Relevant, string Reason) Fallback(JobListing job);

    /// <summary>Applied after the AI too; always wins.</summary>
    (bool Excluded, string Reason) HardExclude(JobListing job);

    /// <summary>Optional label shown on the Discord post (e.g. ".NET").</summary>
    string? Tag(JobListing job);

    /// <summary>Checks an AI "relevant" decision against the job text; returns a rejection reason if the evidence doesn't hold up.</summary>
    string? RejectUnsupportedAi(JobListing job, string reason) => null;

    /// <summary>Clear-cut cases decided by code (consistent run to run); null = ask the AI.</summary>
    (bool Relevant, string Reason)? Decide(JobListing job) => null;
}

/// <summary>Backup-career feed: IT-side data centre / network / telecoms roles. Wraps the original rules unchanged.</summary>
public sealed class BackupRules : IFeedRules
{
    public int ProfileVersion => 7;

    public string Profile => GeminiClassifier.BackupProfile;

    public LocationVerdict Location(JobListing job) => Filters.SydneyVerdict(job);
    public bool PossiblyRelevant(JobListing job) => Filters.LooksPossiblyRelevant(job);
    public (bool Relevant, string Reason) Fallback(JobListing job) => Filters.StrictRule(job);
    public (bool Excluded, string Reason) HardExclude(JobListing job) => Filters.HardExclude(job);
    public string? Tag(JobListing job) => null;
}

/// <summary>Software developer feeds: graduate/junior dev roles, or dev internships.</summary>
public sealed class DevRules(bool internships) : IFeedRules
{
    public int ProfileVersion => 10;

    private const string Candidate = """
        The candidate is a computing science student in Sydney, Australia, graduating mid-2027 (UTS), with a TAFE
        IT diploma and junior developer experience: C#/.NET (ASP.NET Core), SQL, JavaScript/TypeScript, and Zoho
        internal tooling.
        """;

    private const string LocationRule = """
        LOCATION: the job must be in Greater Sydney within about 1 hour's drive of Voyager Point (south-west Sydney,
        near Liverpool), OR fully remote and open to people living in Australia. NOT Wollongong / Illawarra, Central
        Coast, Newcastle, regional NSW, other states (unless fully remote) or overseas.
        """;

    public string Profile => internships
        ? Candidate + """

          RELEVANT: software engineering / developer internships, vacation or summer programs, industry placements
          and similar student programs in software, web, mobile, cloud/DevOps or general technology streams that
          include programming. Any company size.
          NOT RELEVANT: graduate (full-time) roles and regular jobs (separate feed), non-software internships
          (marketing, finance, HR, sales, design-only, business analyst, data analyst, IT support, and non-software
          engineering such as HVAC, mechanical, civil, electrical, chemical or control systems), senior roles.
          """ + LocationRule
        : Candidate + """

          RELEVANT: graduate programs and junior / entry-level / associate software developer or engineer roles in
          any stack (backend, frontend, full stack, web, mobile, .NET, Java, Python, Node, cloud/DevOps, QA/test
          automation), including roles asking for 0-2 years' experience, at companies of any size (small and
          medium companies are just as wanted as big ones). Adjacent software roles count: DevOps, SRE, cloud,
          data engineering, machine learning / AI engineering, QA / test automation. Graduate technology / IT /
          digital programs count.
          PERMANENT FULL-TIME ONLY: contract, contractor, temporary, fixed-term (e.g. "12-month"), maternity/parental
          cover, casual, part-time or day-rate roles are NOT relevant. If the ad doesn't say, assume permanent
          full-time (that's normal in Australia). Graduate programs count as full-time.
          NOT RELEVANT: internships and vacation programs (separate feed), senior / lead / staff / principal /
          manager / architect roles, roles requiring 3+ years' experience, non-software roles (sales, recruiting,
          IT helpdesk / IT support traineeships, hardware technicians, data entry, project/product management,
          pure design, business analyst, data analyst, BI consultant), non-software engineering disciplines (HVAC,
          electrical, mechanical, civil, structural, chemical, mining, process, control systems / OT unless the ad
          is clearly software), and commercial / finance / business graduate programs.
          EXPERIENCE: graduate and junior ads in Australia often still ask for "1-2 years", "2+ years" or "1-3 years";
          those ARE relevant (asks of up to 2 years, including "2+ years" and ranges starting at 1 or 2).
          NOT relevant: asks of 3+ years, "a few years", or senior / lead / staff / principal level.
          EVIDENCE IS REQUIRED. When you mark a job relevant, the reason MUST start with one of:
            title: <word>          when the title itself says graduate / junior / entry / associate / intern
                                   (this proves the level only). You still decide whether it is a software
                                   role: a generic title like "Graduate Engineer" or "Graduate Program" is only
                                   relevant if the ad shows a software / technology / IT stream; otherwise mark
                                   it NOT relevant.
            asks: "<exact quote>"  an exact short quote stating HOW MUCH experience is asked, e.g. asks: "1-2 years"
                                   (a quote without an amount, like "professional experience", does not count)
            junior: "<exact quote>" an exact short quote showing it suits juniors, e.g. junior: "graduates welcome"
          Quotes must be copied exactly from the job text. If you cannot find such evidence (e.g. a plain
          "Software Engineer" title with no experience info), mark it NOT relevant. Support / helpdesk / customer
          support engineer roles are NOT relevant.
          """ + LocationRule;

    private static readonly Regex DevWords = new(
        @"develop|engineer|software|programmer|coder|full[\s-]?stack|front[\s-]?end|back[\s-]?end|\bweb\b|\.net|c#|" +
        @"\bjava\b|python|typescript|javascript|react|angular|\bnode\b|mobile|\bios\b|android|devops|cloud|platform|" +
        @"\bsre\b|automation|\bqa\b|test|technology|\bit\b|graduate program|tech",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InternWords = new(
        @"\bintern\b|internship|vacation|summer\s+(program|intern|associate)|work\s+experience|industry\s+placement|" +
        @"placement\s+program|winter\s+(program|intern)|clerkship|co-?op\b|student\s+program|penultimate",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EntryWords = new(
        @"junior|\bjnr\b|(?<!(under|post)[\s-]?)graduate|\bgrads?\b|entry[\s-]?level|associate|early[\s-]?career|apprentice|trainee|cadet|" +
        @"\b(engineer|developer)\s+(i|1)\b|level\s+1|new\s+grad",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A clear software role in the title. Narrower than DevWords on purpose: no plain "engineer", "development",
    // "IT", "technology", "tech", "platform", "automation" or "test", which also match non-software jobs.
    private static readonly Regex SoftwareWords = new(
        // (No "coder": "Clinical Coder" is a health-records job. No bare "QA" / "quality engineer": also manufacturing.)
        @"software|developer|\bdev\b|programmer|full[\s-]?stack|front[\s-]?end|back[\s-]?end|\bweb\b|\.net|c#|" +
        @"\bjava\b|python|typescript|javascript|\breact\b|angular|\bnode\b|mobile|\bios\b|android|devops|\bsre\b|" +
        @"site\s+reliability|cloud|platform\s+engineer|data\s+engineer|machine\s+learning|\bml\b|\bai\b(?:[\s/&-]+\w+){0,2}?[\s/-]+(engineer|developer)|\b(engineer|developer)\s*[-–:,(]\s*ai\b|" +
        @"qa\s+automation|test\s+automation|automation\s+test",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Technology graduate programs ("Technology Graduate Program", "Graduate Program – Digital & Information Technology")
    // are always wanted, so they count as a software title...
    private static readonly Regex TechProgramWords = new(
        // IT must be upper case ("it" is an ordinary word); "tech" alone often means technician, so only "Tech Graduate(s)".
        @"(?=.*\b(graduates?|grads?|intakes?)\b)(?=.*(\btechnology\b|(?-i:\bIT\b)|\bict\b|\bdigital\b|\btech\s+(graduates?|grads?|intakes?)\b))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ...unless the title names a non-software stream ("Digital Communications Graduate" is a PR job).
    private static readonly Regex TechProgramGuard = new(
        @"\brisk\b|marketing|support|audit|sales|consult|school[\s-]?based|business\s+analy|" +
        // Anchored so real tech programs survive: "Telecommunications", "Content Platforms", "Solution/Systems Design",
        // "Product Design & Engineering" are not guarded.
        @"(?<!tele)\bcommunications?\b|\bmedia\b|\bdigital\s+content\b|\bcontent\s+(creat|writ|market|produc|strateg)|" +
        @"\b(graphic|visual|interior|fashion|digital|ux|ui)\s+design\b(?!.*engineer)|" +
        @"\bhr\b|human\s+resources|\bpeople\b|finance|legal|procurement",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Non-software titles that DevWords lets through. Only excluded when the title has no software word,
    // so "Graduate Embedded Software Engineer (Electrical)" is kept.
    private static readonly Regex NonSoftwareTitle = new(
        @"hvac|electrical|mechatronic|process\s+engineer|control\s+systems?|\bot\b|operational\s+technology|commercial|" +
        @"business\s+(analyst|intelligence)|data\s+analyst|it\s+support|desktop\s+support|it\s+traineeship|school[\s-]?based",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The title names a software role, or a technology graduate program.</summary>
    public static bool IsSoftwareTitle(string title) =>
        SoftwareWords.IsMatch(title) ||
        (TechProgramWords.IsMatch(title) && !TechProgramGuard.IsMatch(title) && !NonSoftwareTitle.IsMatch(title));

    /// <summary>The title alone shows a junior software role (or a software internship): no AI needed.</summary>
    private bool TitleIsEvidence(string title) =>
        IsSoftwareTitle(title) && (EntryWords.IsMatch(title) || (internships && InternWords.IsMatch(title)));

    private static readonly Regex SeniorWords = new(
        @"\b(senior|snr\.?|sr\.?|lead|principal|staff|manager|director|head|chief|architect|expert|vp|president|" +
        @"level\s+[3-9]|iii|iv)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NonSoftwareWords = new(
        @"\b(hardware\s+engineer|support\s+(engineer|specialist|analyst)|customer\s+support|help\s*desk|service\s+desk|technical\s+support|" +
        @"sales|account\s+(manager|executive)|recruit|marketing|finance|accountant|payroll|legal|lawyer|" +
        @"customer\s+(success|service)|business\s+development|nurse|teacher|driver|electrician|mechanic|civil|" +
        @"structural|mechanical|chemical|mining|retail|hospitality|warehouse)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Not permanent full-time. Checked on the title and on the employment type / ad text.
    private static readonly Regex ContractTitle = new(
        @"\bcontract(or)?\b|\btemp(orary)?\b|fixed[\s-]?term|\b\d+\s*(-|–)?\s*months?\b|maternity|parental\s+leave|" +
        @"\bcasual\b|part[\s-]?time|\bfreelance\b|day\s+rate|daily\s+rate|\bsecondment\b|\bftc\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ContractEmploymentType = new(
        @"employment\s+type:\s*(contract|contractor|temporary|temp|part[\s-]?time|casual|fixed[\s-]?term|freelance|seasonal)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ContractText = new(
        @"fixed[\s-]?term|\b\d+\s*(-|–)?\s*month\s+(contract|role|position|assignment)|contract\s+(role|position|basis|opportunity)|" +
        @"initial\s+\d+\s*(-|–)?\s*month|temporary\s+(role|position|opportunity|assignment)|daily\s+rate|day\s+rate|" +
        @"\bper\s+day\b|maternity\s+(leave\s+)?cover|parental\s+leave\s+cover|casual\s+(role|position)|part[\s-]?time\s+(role|position)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Why a dev role isn't permanent full-time, or null if nothing says so (assumed permanent).</summary>
    public static string? NotPermanentReason(JobListing job)
    {
        if (ContractTitle.IsMatch(job.Title)) return "contract / temporary / part-time (title)";
        if (ContractEmploymentType.IsMatch(job.Summary)) return "contract / temporary / part-time (employment type)";
        if (ContractText.IsMatch(job.Summary)) return "contract / temporary / part-time (ad text)";
        return null;
    }

    private static readonly Regex DotNetWords = new(@"c#|\.net\b|dotnet|asp\.net|blazor", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Other states / cities named in the title or location (a remote role "for Western AU" isn't open to Sydney).
    private static readonly Regex OtherState = new(
        @"western\s+au(stralia)?|\bperth\b|\bvictoria\b|\bmelbourne\b|\bvic\b|queensland|brisbane|\bqld\b|" +
        @"south\s+australia|adelaide|tasmania|hobart|northern\s+territory|darwin|canberra|new\s+zealand|auckland|wellington",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public LocationVerdict Location(JobListing job)
    {
        var loc = job.Location.ToLowerInvariant();
        var text = (job.Title + " " + job.Location).ToLowerInvariant();
        if (OtherState.IsMatch(text) && !Regex.IsMatch(text, @"sydney|\bnsw\b|new south wales")) return LocationVerdict.No;
        var verdict = Filters.SydneyVerdict(job);
        if (Regex.IsMatch(text, @"\bremote\b|work from home|\bwfh\b|anywhere"))
        {
            // Remote only counts if it's open to Australia; "US - Remote", "Canada-Remote" etc. are out.
            if (verdict == LocationVerdict.Yes) return LocationVerdict.Yes;
            return Regex.IsMatch(text, @"australia|\baus?\b|\banz\b|\bapac\b|asia[\s-]?pacific|\bnsw\b|sydney")
                ? LocationVerdict.Unknown   // AI double-checks
                : LocationVerdict.No;
        }
        if (verdict == LocationVerdict.Yes && Regex.IsMatch(loc.Trim(), @"^(au|aus|australia)$")) return LocationVerdict.Unknown;
        return verdict;
    }

    public bool PossiblyRelevant(JobListing job)
    {
        var isIntern = InternWords.IsMatch(job.Title);
        if (internships != isIntern) return false;            // internships go to one feed, jobs to the other
        return DevWords.IsMatch(job.Title) || IsSoftwareTitle(job.Title) || (internships && DevWords.IsMatch(job.Summary));
    }

    public (bool Relevant, string Reason) Fallback(JobListing job)
    {
        if (HardExclude(job) is { Excluded: true } hx) return (false, hx.Reason);
        if (internships)
            return IsSoftwareTitle(job.Title) || SoftwareWords.IsMatch(job.Summary)
                ? (true, "keyword rule: software internship")
                : (false, "keyword rule: no software signal");
        return TitleIsEvidence(job.Title)
            ? (true, "keyword rule: graduate / junior software title")
            : (false, "keyword rule: no graduate/junior software title");
    }

    public (bool Excluded, string Reason) HardExclude(JobListing job)
    {
        if (SeniorWords.IsMatch(job.Title)) return (true, "rule: senior/lead title");
        if (NonSoftwareWords.IsMatch(job.Title)) return (true, "rule: non-software role");
        if (!IsSoftwareTitle(job.Title) && NonSoftwareTitle.IsMatch(job.Title)) return (true, "rule: non-software role");
        if (!internships && InternWords.IsMatch(job.Title)) return (true, "rule: internship (goes to #internships)");
        if (!internships && NotPermanentReason(job) is { } why) return (true, "rule: " + why);
        return (false, "");
    }

    public string? Tag(JobListing job) =>
        DotNetWords.IsMatch(job.Title + " " + job.Summary) ? "🟣 .NET / C#" : null;

    // "2+ years of experience", "1-2 years' commercial experience", "at least 3 years experience", "3 yrs exp"
    private static readonly Regex ExperienceAsk = new(
        @"(?<min>\d{1,2})\s*\+?\s*(?:(?:-|–|to)\s*(?<max>\d{1,2})\s*\+?\s*)?(?:years?|yrs)['’]?\s+(?:of\s+)?(?:[\w/.+#-]+\s+){0,5}?(?:experience|exp\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public (bool Relevant, string Reason)? Decide(JobListing job)
    {
        if (TitleIsEvidence(job.Title))
            return (true, "title: " + (EntryWords.Match(job.Title) is { Success: true } e ? e.Value : InternWords.Match(job.Title).Value));
        if (internships) return null;
        var asks = ExperienceAsk.Matches(job.Summary).Select(x => (Min: int.Parse(x.Groups["min"].Value), Text: x.Value))
            .Where(x => x.Min is > 0 and <= 15).ToList();
        if (asks.Count == 0) return null;
        var lowest = asks.MinBy(x => x.Min);
        return lowest.Min <= 2
            ? (true, $"asks: \"{lowest.Text.Trim()}\"")
            : (false, $"asks 3+ years: \"{lowest.Text.Trim()}\"");
    }

    private static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9+]+", " ").Trim();

    /// <summary>
    /// The AI must back up "relevant" with evidence that the role is JUNIOR, so it can't call a plain
    /// "Software Engineer" junior on a guess. This only checks the level: whether the job is a software role is the
    /// AI's judgement. Clearly non-software titles (HVAC, BA, electrical...) are hard-excluded before the AI sees
    /// them; lookalikes such as "Graduate Lab Tech" or "Mainfreight Graduate Program" rely on the AI saying no.
    /// </summary>
    public string? RejectUnsupportedAi(JobListing job, string reason)
    {
        if (TitleIsEvidence(job.Title)) return null; // title is evidence
        // Internship feed: every listing here already has an internship word in its title (PossiblyRelevant), so the
        // level is proven and there's nothing to quote. The intern AI isn't asked for evidence at all.
        if (internships && InternWords.IsMatch(job.Title)) return null;
        var r = reason.StartsWith("AI:", StringComparison.Ordinal) ? reason[3..].Trim() : reason.Trim();
        // "title: Graduate" is enough when the title really has an entry-level word: the title proves the level,
        // and the AI has judged it a software role (e.g. "2027 Graduate Program – Information Systems").
        if (Regex.IsMatch(r, @"^title\s*:", RegexOptions.IgnoreCase) &&
            (EntryWords.IsMatch(job.Title) || (internships && InternWords.IsMatch(job.Title))))
            return null;
        var m = Regex.Match(r, "^(asks|junior)\\s*:\\s*[\"“”']([^\"“”']{3,120})[\"“”']", RegexOptions.IgnoreCase);
        if (!m.Success) return "AI gave no evidence of a junior-level role";
        var quote = Norm(m.Groups[2].Value);
        var text = Norm(job.Title + " " + job.Summary);
        if (quote.Length == 0 || !text.Contains(quote)) return $"AI evidence not found in the ad (\"{m.Groups[2].Value}\")";
        if (m.Groups[1].Value.Equals("asks", StringComparison.OrdinalIgnoreCase))
        {
            // The quoted ask must state an amount of experience, and it must be about 3 years or less.
            if (!Regex.IsMatch(quote, @"\d|\b(one|two|a|couple)\b.{0,12}\b(year|yr)", RegexOptions.IgnoreCase))
                return $"AI quote doesn't state how much experience (\"{m.Groups[2].Value}\")";
            var years = Regex.Matches(quote, @"\d+").Select(x => int.Parse(x.Value)).Where(n => n is > 0 and < 30).ToList();
            if (years.Count > 0 && years.Min() > 2) return $"asks 3+ years (\"{m.Groups[2].Value}\")";
        }
        return null;
    }
}
