using JobWatcher.Backup.Core;

namespace JobWatcher.Backup;

/// <summary>Offline checks of the tracking logic (`dotnet run -- selftest`). No network needed.</summary>
public static class SelfTest
{
    private static int _failures;

    public static int Run()
    {
        TestNewThenClosedThenReopened();
        TestRepostWithNewId();
        TestFailedSourceNeverCloses();
        TestFirstRunIsSilent();
        TestFilters();
        TestCrossSourceDuplicates();
        TestDevRules();

        Console.WriteLine(_failures == 0 ? "All self-tests passed." : $"{_failures} self-test(s) FAILED.");
        return _failures == 0 ? 0 : 1;
    }

    private static readonly DateTimeOffset Day0 = new(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static JobListing Job(string id, string title, string company = "Amazon Web Services") =>
        new("AWS", id, title, company, "Sydney, New South Wales, AUS", $"https://example/{id}");

    private static SourceResult Ok(params JobListing[] jobs) => new("AWS", true, jobs);

    private static List<JobChange> Step(WatcherState s, SourceResult r, int day, bool firstRun = false)
    {
        var now = Day0.AddDays(day);
        foreach (var l in Tracker.RecordSightings(s, [r], now))
            s.Jobs[l.Key].Relevant = true; // pretend everything is relevant
        return Tracker.Apply(s, [r], now, firstRun).Changes;
    }

    private static void TestNewThenClosedThenReopened()
    {
        var s = new WatcherState();
        var trainee = Job("1", "Datacenter IT Technician Trainee (6 months)");
        Step(s, Ok(), 0, firstRun: true);

        var c = Step(s, Ok(trainee), 1);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.New, "new listing is posted as New");

        c = Step(s, Ok(trainee), 2);
        Check(c.Count == 0, "same listing next day is not re-posted");

        Step(s, Ok(), 3);
        Check(s.Jobs["AWS:1"].Status == JobStatus.Open, "one missed run does not close a listing");
        Step(s, Ok(), 4);
        Check(s.Jobs["AWS:1"].Status == JobStatus.Closed, "two missed runs close a listing");

        c = Step(s, Ok(trainee), 5);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.Reopened, "same id coming back is posted as Reopened");
    }

    private static void TestRepostWithNewId()
    {
        var s = new WatcherState();
        Step(s, Ok(), 0, firstRun: true);
        Step(s, Ok(Job("10", "Datacenter IT Technician Trainee (6 months), Data Centre Operations, Sydney")), 1);
        Step(s, Ok(), 2); Step(s, Ok(), 3); // closes

        var c = Step(s, Ok(Job("11", "Data Center IT Technician Trainee (12 months), Data Centre Operations")), 10);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.Reposted && c[0].RepostOf?.Listing.Id == "10",
            "new id with similar title at same company is posted as Reposted");

        c = Step(s, Ok(Job("11", "Data Center IT Technician Trainee (12 months), Data Centre Operations"),
                       Job("12", "Software Development Engineer")), 11);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.New, "unrelated title is New, not Reposted");
    }

    private static void TestFailedSourceNeverCloses()
    {
        var s = new WatcherState();
        Step(s, Ok(), 0, firstRun: true);
        Step(s, Ok(Job("20", "Data Centre Technician")), 1);
        var failed = new SourceResult("AWS", false, [], "timeout");
        for (var d = 2; d < 6; d++) Tracker.Apply(s, [failed], Day0.AddDays(d), false);
        Check(s.Jobs["AWS:20"].Status == JobStatus.Open, "a failing source never closes its listings");
    }

    private static void TestFirstRunIsSilent()
    {
        var s = new WatcherState();
        var c = Step(s, Ok(Job("30", "Data Centre Technician")), 0, firstRun: true);
        Check(c.Count == 0, "first run does not spam individual New posts");
    }

    private static void TestFilters()
    {
        JobListing L(string title, string loc) => new("X", "1", title, "Co", loc, "u");
        Check(Filters.InSydneyArea(L("t", "Horsley Park, NSW, Australia")), "suburb counts as Sydney");
        Check(Filters.InSydneyArea(L("t", "Australia")), "national 'Australia' program kept");
        Check(!Filters.InSydneyArea(L("t", "Port Melbourne, VIC")), "Melbourne excluded");
        Check(Filters.InSydneyArea(L("t", "Campbelltown, NSW")), "Campbelltown counts as Sydney");
        Check(Filters.InSydneyArea(L("t", "Narellan, New South Wales")), "Narellan counts as Sydney");
        Check(Filters.InSydneyArea(L("t", "3 Locations")), "unresolved multi-site passed to AI");
        Check(!Filters.InSydneyArea(L("t", "Wollongong, New South Wales, Australia")), "Wollongong excluded");
        Check(!Filters.InSydneyArea(L("t", "Gosford, NSW")), "Central Coast excluded");
        Check(Filters.InSydneyArea(L("t", "Auburn, NSW, AU, 2144")), "Sydney postcode kept");
        Check(Filters.InSydneyArea(L("t", "Oran Park, NSW, AU, 2570")), "Macarthur postcode kept");
        Check(!Filters.InSydneyArea(L("t", "Hamilton, NSW, AU, 2303")), "Newcastle postcode excluded");
        Check(Filters.SydneyVerdict(L("t", "Somewhere Unknown, New South Wales")) == LocationVerdict.Unknown, "unknown NSW suburb goes to AI");
        Check(Filters.InSydneyArea(L("t", "Port Melbourne / Sydney, Australia")), "multi-site including Sydney kept");
        Check(!Filters.InSydneyArea(L("t", "Port Melbourne / Derrimut, Australia")), "multi-site without Sydney excluded");
        Check(!Filters.InSydneyArea(L("t", "South Grafton, NSW, AU, 2460")), "regional NSW excluded");
        // IT side: kept
        Check(Filters.StrictRule(L("Datacenter IT Technician Trainee (6 months)", "Sydney")).Relevant, "DC IT trainee kept");
        Check(Filters.StrictRule(L("Data Centre Technician - Trainee Program (Australia)", "Australia")).Relevant, "DC technician trainee program kept");
        Check(Filters.StrictRule(L("Data Center IT Operations Technician, Data Center Operations", "Sydney")).Relevant, "DC IT ops technician kept");
        Check(Filters.StrictRule(L("Telecommunications (Operational Technology) Apprentice", "Sydney")).Relevant, "Sydney Trains telecoms apprentice kept");
        Check(Filters.StrictRule(L("IT Support Technician - Onsite", "Sydney")).Relevant, "on-site IT support kept");
        Check(Filters.StrictRule(L("Junior Network Technician", "Sydney")).Relevant, "junior network technician kept");
        // Facilities / other / not wanted: dropped
        Check(!Filters.StrictRule(L("Data Center Technical Operations Engineer, SYD - East DCEO", "Sydney")).Relevant, "facilities tech ops engineer dropped");
        Check(!Filters.StrictRule(L("Data Center Engineering Operations Trainee", "Sydney")).Relevant, "facilities trainee dropped");
        Check(!Filters.StrictRule(L("Critical Environment Technician (Business Hours)", "Eastern Creek")).Relevant, "critical environment technician dropped");
        Check(!Filters.StrictRule(L("Facility Operations Center Eng, Facility Operations Center (FOC)", "Sydney")).Relevant, "facility ops dropped");
        Check(!Filters.StrictRule(L("Data Center Security Specialist, Non Traditional Environment (NTE)", "Sydney")).Relevant, "physical security dropped");
        Check(!Filters.StrictRule(L("Trainee Driver", "Sydney")).Relevant, "train driver trainee dropped");
        Check(!Filters.StrictRule(L("Signal Electrician Apprentice", "Sydney")).Relevant, "signal electrician dropped");
        Check(!Filters.StrictRule(L("Service Desk Analyst - Contact Centre", "Sydney")).Relevant, "phone service desk dropped");
        Check(!Filters.StrictRule(L("Senior Data Center Support Services Technician", "Sydney")).Relevant, "senior dropped");
        Check(!Filters.StrictRule(L("Logistics Specialist, Data Center Operations, SYD InfraOps", "Sydney")).Relevant, "logistics dropped");
        Check(!Filters.StrictRule(L("Software Development Engineer, Data Center Life Cycle (DCLC)", "Sydney")).Relevant, "software dev dropped");
        Check(Filters.HardExclude(L("NW Deployment Build Lead, Global Network Delivery", "Sydney")).Excluded, "lead title hard-excluded");
        Check(Filters.HardExclude(L("Senior Data Center Support Services Technician", "North Ryde")).Excluded, "senior title hard-excluded");
        Check(Filters.HardExclude(L("Data Center Technical Operations Engineer", "Sydney")).Excluded, "tech ops engineer hard-excluded");
        Check(!Filters.HardExclude(L("Desktop Support Engineer - Sydney", "Sydney")).Excluded, "desktop support not hard-excluded");
        Check(!Filters.HardExclude(L("Datacenter IT Technician Trainee (6 months)", "Sydney")).Excluded, "DC IT trainee not hard-excluded");
        Check(Filters.TitleSimilarity("Datacenter IT Technician Trainee (6 months)", "Data Center IT Technician Trainee") >= 0.75,
            "spelling variants treated as same title");
    }

    private static void TestCrossSourceDuplicates()
    {
        var s = new WatcherState();
        var board = new JobListing("Greenhouse", "atl-1", "Graduate Software Engineer", "Atlassian", "Sydney", "u1");
        var agg = new JobListing("Adzuna", "99", "Graduate Software Engineer", "Atlassian Pty Ltd", "Sydney, NSW", "u2");
        var now = Day0;
        Tracker.RecordSightings(s, [new SourceResult("Greenhouse", true, [board]), new SourceResult("Adzuna", true, [agg])], now);
        foreach (var t in s.Jobs.Values) t.Relevant = true;
        var c = Tracker.Apply(s, [new SourceResult("Greenhouse", true, [board]), new SourceResult("Adzuna", true, [agg])], now, false).Changes;
        Check(c.Count == 1 && c[0].Job.Listing.Source == "Greenhouse", "same job from board + Adzuna posted once (board wins)");
        Check(Tracker.SameCompany("Atlassian", "Atlassian Pty Ltd") && !Tracker.SameCompany("Canva", "Atlassian"), "company names compared loosely");
    }

    private static void TestDevRules()
    {
        var dev = new DevRules(internships: false);
        var intern = new DevRules(internships: true);
        JobListing L(string title, string loc = "Sydney NSW") => new("X", "1", title, "Co", loc, "u");
        Check(dev.PossiblyRelevant(L("Junior Software Developer")), "dev: junior developer is a candidate");
        Check(!dev.PossiblyRelevant(L("Software Engineering Intern")), "dev: internships go elsewhere");
        Check(intern.PossiblyRelevant(L("Software Engineering Intern")), "intern: SE intern is a candidate");
        Check(!intern.PossiblyRelevant(L("Graduate Software Engineer")), "intern: grad roles go elsewhere");
        Check(dev.HardExclude(L("Senior Software Engineer")).Excluded, "dev: senior excluded");
        Check(dev.HardExclude(L("Snr. Developer")).Excluded, "dev: snr. excluded");
        Check(dev.Fallback(L("Graduate Developer")).Relevant, "dev fallback: graduate kept");
        Check(!dev.Fallback(L("Software Engineer")).Relevant, "dev fallback: plain title needs AI");
        Check(dev.Location(L("t", "Remote, Australia")) == LocationVerdict.Unknown, "dev: remote AU goes to AI");
        Check(dev.Location(L("t", "Wollongong, NSW")) == LocationVerdict.No, "dev: Wollongong excluded");
        Check(dev.Location(L("DevOps Support Engineer (Western AU)", "Australia")) == LocationVerdict.No, "dev: WA-only remote excluded");
        Check(dev.Location(L("t", "Port Melbourne / Sydney, Australia")) != LocationVerdict.No, "dev: multi-site incl. Sydney kept");
        Check(dev.HardExclude(L("Customer Support Engineer", "Remote - Australia")).Excluded, "dev: support engineer excluded");
        var plain = new JobListing("X", "1", "Software Engineer", "Co", "Sydney", "u", Summary: "We want 1-2 years of experience with C#.");
        Check(dev.RejectUnsupportedAi(plain, "AI: asks: \"1-2 years\" fits") == null, "evidence: real quote accepted");
        Check(dev.RejectUnsupportedAi(plain, "AI: Software engineer role in Sydney") != null, "evidence: no quote rejected");
        var vague = plain with { Summary = "Professional experience building and shipping software." };
        Check(dev.RejectUnsupportedAi(vague, "AI: asks: \"Professional experience building and shipping software\"") != null, "evidence: ask without an amount rejected");
        Check(dev.RejectUnsupportedAi(plain, "AI: junior: \"graduates welcome\"") != null, "evidence: invented quote rejected");
        var five = plain with { Summary = "Requires 5+ years of experience." };
        Check(dev.RejectUnsupportedAi(five, "AI: asks: \"5+ years\"") != null, "evidence: 5+ years rejected");
        Check(dev.RejectUnsupportedAi(L("Graduate Software Engineer"), "AI: whatever") == null, "evidence: title counts");
        Check(dev.HardExclude(L("Cloud DevOps (Temporary Opportunity up to 11 months)")).Excluded, "perm-only: temporary title excluded");
        Check(dev.HardExclude(L("Software Engineer - 12 Month Contract")).Excluded, "perm-only: 12 month contract excluded");
        Check(dev.HardExclude(new JobListing("X","1","Software Engineer","Co","Sydney","u", Summary: "Employment type: Contract. Build APIs.")).Excluded, "perm-only: ATS contract type excluded");
        Check(dev.HardExclude(new JobListing("X","1","Developer","Co","Sydney","u", Summary: "This is a fixed-term role until June.")).Excluded, "perm-only: fixed-term text excluded");
        Check(!dev.HardExclude(new JobListing("X","1","Junior Developer","Co","Sydney","u", Summary: "Employment type: Full-time. Work on smart contracts.")).Excluded, "perm-only: full-time kept, 'smart contracts' ok");
        Check(!dev.HardExclude(L("Junior Developer")).Excluded, "perm-only: unstated assumed permanent");
        Check(!intern.HardExclude(L("Software Engineering Intern - 12 weeks")).Excluded, "internships can be fixed-term");
        JobListing S(string title, string summary) => new("X", "1", title, "Co", "Sydney", "u", Summary: summary);
        Check(dev.Decide(S("Site Reliability Engineer", "You have 2+ years of experience with Linux."))?.Relevant == true, "decide: 2+ years in");
        Check(dev.Decide(S("Software Engineer", "Requires 1-2 years' commercial experience in C#."))?.Relevant == true, "decide: 1-2 years in");
        Check(dev.Decide(S("Software Engineer", "5+ years of professional software development experience."))?.Relevant == false, "decide: 5+ years out");
        Check(dev.Decide(S("Software Engineer", "3+ years of software development experience."))?.Relevant == false, "decide: 3+ years out");
        Check(dev.Decide(S("Software Engineer", "1-3 years of experience with React."))?.Relevant == true, "decide: 1-3 years in");
        Check(dev.Location(L("t", "US - Remote")) == LocationVerdict.No, "remote US excluded");
        Check(dev.Location(L("t", "Toronto, Vancouver, Canada-Remote")) == LocationVerdict.No, "remote Canada excluded");
        Check(dev.Location(L("t", "Remote - Australia")) == LocationVerdict.Unknown, "remote AU to AI");
        Check(dev.Decide(S("Software Engineer", "We've been in business for 10 years. Great culture.")) == null, "decide: company age ignored");
        Check(dev.Decide(S("Graduate Developer", "anything"))?.Relevant == true, "decide: graduate title in");
        Check(dev.Decide(S("Backend Engineer", "Build APIs in Go.")) == null, "decide: unclear goes to AI");
        Check(dev.Tag(new JobListing("X", "1", "Junior C# Developer", "Co", "Sydney", "u")) != null, "dev: .NET tag");
    }

    private static void Check(bool ok, string name)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        if (!ok) _failures++;
    }
}
