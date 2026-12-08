using static JobWatcher.Backup.Tests.TestData;

namespace JobWatcher.Backup.Tests;

public class DevRulesTests
{
    private readonly DevRules _dev = new(internships: false);
    private readonly DevRules _intern = new(internships: true);

    [Fact]
    public void CandidatesAreSplitBetweenDevAndInternFeeds()
    {
        Assert.True(_dev.PossiblyRelevant(Listing("Junior Software Developer", "Sydney NSW")));
        Assert.False(_dev.PossiblyRelevant(Listing("Software Engineering Intern", "Sydney NSW")));
        Assert.True(_intern.PossiblyRelevant(Listing("Software Engineering Intern", "Sydney NSW")));
        Assert.False(_intern.PossiblyRelevant(Listing("Graduate Software Engineer", "Sydney NSW")));
    }

    [Theory]
    [InlineData("Senior Software Engineer", "Sydney", "", true)]
    [InlineData("Snr. Developer", "Sydney", "", true)]
    [InlineData("Customer Support Engineer", "Remote - Australia", "", true)]
    [InlineData("Cloud DevOps (Temporary Opportunity up to 11 months)", "Sydney", "", true)] // perm only
    [InlineData("Software Engineer - 12 Month Contract", "Sydney", "", true)]
    [InlineData("Software Engineer", "Sydney", "Employment type: Contract. Build APIs.", true)]
    [InlineData("Developer", "Sydney", "This is a fixed-term role until June.", true)]
    [InlineData("Junior Developer", "Sydney", "Employment type: Full-time. Work on smart contracts.", false)]
    [InlineData("Junior Developer", "Sydney", "", false)] // unstated = assumed permanent
    public void DevHardExclude(string title, string location, string summary, bool excluded) =>
        Assert.Equal(excluded, _dev.HardExclude(Listing(title, location, summary)).Excluded);

    [Fact]
    public void InternshipsMayBeFixedTerm() =>
        Assert.False(_intern.HardExclude(Listing("Software Engineering Intern - 12 weeks")).Excluded);

    [Theory]
    [InlineData("Graduate Developer", true)]
    [InlineData("Software Engineer", false)] // plain title needs AI
    [InlineData("Graduate Electrical Engineer", false)]
    [InlineData("Mainfreight Graduate Program", false)]
    [InlineData("Technology Graduate Program", true)]
    public void Fallback(string title, bool relevant) =>
        Assert.Equal(relevant, _dev.Fallback(Listing(title)).Relevant);

    [Theory]
    [InlineData("t", "Remote, Australia", LocationVerdict.Unknown)]
    [InlineData("t", "Wollongong, NSW", LocationVerdict.No)]
    [InlineData("DevOps Support Engineer (Western AU)", "Australia", LocationVerdict.No)]
    [InlineData("t", "US - Remote", LocationVerdict.No)]
    [InlineData("t", "Toronto, Vancouver, Canada-Remote", LocationVerdict.No)]
    [InlineData("t", "Remote - Australia", LocationVerdict.Unknown)]
    public void Location(string title, string location, LocationVerdict expected) =>
        Assert.Equal(expected, _dev.Location(Listing(title, location)));

    [Fact]
    public void MultiSiteIncludingSydneyKept() =>
        Assert.NotEqual(LocationVerdict.No, _dev.Location(Listing("t", "Port Melbourne / Sydney, Australia")));

    private static readonly JobListing Plain = Listing("Software Engineer", summary: "We want 1-2 years of experience with C#.");

    [Fact]
    public void RealQuoteAccepted() => Assert.Null(_dev.RejectUnsupportedAi(Plain, "AI: asks: \"1-2 years\" fits"));

    [Fact]
    public void TitleCountsAsEvidence() => Assert.Null(_dev.RejectUnsupportedAi(Listing("Graduate Software Engineer"), "AI: whatever"));

    [Theory]
    [InlineData("We want 1-2 years of experience with C#.", "AI: Software engineer role in Sydney")]  // no quote
    [InlineData("Professional experience building and shipping software.", "AI: asks: \"Professional experience building and shipping software\"")] // no amount
    [InlineData("We want 1-2 years of experience with C#.", "AI: junior: \"graduates welcome\"")]   // invented quote
    [InlineData("Requires 5+ years of experience.", "AI: asks: \"5+ years\"")]
    public void UnsupportedAiDecisionRejected(string summary, string reason) =>
        Assert.NotNull(_dev.RejectUnsupportedAi(Plain with { Summary = summary }, reason));

    [Theory]
    [InlineData("Site Reliability Engineer", "You have 2+ years of experience with Linux.", true)]
    [InlineData("Software Engineer", "Requires 1-2 years' commercial experience in C#.", true)]
    [InlineData("Software Engineer", "5+ years of professional software development experience.", false)]
    [InlineData("Software Engineer", "3+ years of software development experience.", false)]
    [InlineData("Software Engineer", "1-3 years of experience with React.", true)]
    [InlineData("Graduate Developer", "anything", true)]
    public void DecideClearCases(string title, string summary, bool relevant) =>
        Assert.Equal(relevant, _dev.Decide(Listing(title, summary: summary))?.Relevant);

    [Theory]
    [InlineData("Software Engineer", "We've been in business for 10 years. Great culture.")] // company age ignored
    [InlineData("Backend Engineer", "Build APIs in Go.")]
    public void UnclearCasesGoToAi(string title, string summary) =>
        Assert.Null(_dev.Decide(Listing(title, summary: summary)));

    [Fact]
    public void DotNetRolesTagged() => Assert.NotNull(_dev.Tag(Listing("Junior C# Developer")));

    // --- Only software titles skip the AI (ProfileVersion 8) ---

    [Theory]
    [InlineData("Graduate Engineer - HVAC")]
    [InlineData("Graduate Electrical Engineer")]
    [InlineData("Graduate Program - Commercial Graduate")]
    [InlineData("Project Grace: Business Analyst Graduate Program")]
    [InlineData("Project Grace: Data Analyst Graduate Program")]
    [InlineData("Business Intelligence Consultant Graduate Program")]
    [InlineData("Traineeship: IT Support")]
    [InlineData("IT Traineeship (School Based)")]
    public void NonSoftwareGraduateTitlesHardExcluded(string title) =>
        Assert.True(_dev.HardExclude(Listing(title)).Excluded);

    [Theory]
    [InlineData("Mainfreight Graduate Program")]
    [InlineData("Graduate Engineer")]
    [InlineData("Junior Systems Engineer")]
    public void GenericGraduateTitlesGoToAi(string title)
    {
        Assert.False(_dev.HardExclude(Listing(title)).Excluded);
        Assert.Null(_dev.Decide(Listing(title)));
    }

    // ProfileVersion 10: "title:" proves the level only; the AI judges whether a generic program is software.
    [Fact]
    public void GenericTitleProvesLevelOnly()
    {
        var job = Listing("Mainfreight Graduate Program");
        Assert.Null(_dev.Decide(job)); // the code shortcut doesn't keep it
        Assert.Null(_dev.RejectUnsupportedAi(job, "AI: title: Graduate"));
    }

    [Fact]
    public void GenericTitleWithRealQuoteAccepted() =>
        Assert.Null(_dev.RejectUnsupportedAi(
            Listing("Mainfreight Graduate Program", summary: "Join our software development stream. Graduates welcome."),
            "AI: junior: \"Graduates welcome\""));

    [Theory]
    [InlineData("Graduate Software Developer")]
    [InlineData("Junior .NET Developer (AI-Assisted)")]
    [InlineData("Backend Software Engineer Graduate (TikTok Foundation) 2027 Start")]
    [InlineData("Site Reliability Engineer Graduate (Technical Infrastructure) 2027 Start")]
    [InlineData("Junior DevOps Engineer")]
    [InlineData("Project Grace: Software Development Graduate Program")]
    [InlineData("Graduate/ Junior Software Engineer")]
    [InlineData("Graduate AI Engineer")]
    public void RealSoftwareTitlesStayRelevant(string title) => AssertKeptByTitle(title);

    [Theory]
    [InlineData("Technology Graduate Program")]
    [InlineData("Technology Graduate Program 2027")]
    [InlineData("IT Graduate Program 2027")]
    [InlineData("Sydney Water Graduate Program 2027 – Digital & Information Technology")]
    [InlineData("Digital & Technology Graduate Intake")]
    public void TechnologyGraduateProgramsAlwaysKept(string title)
    {
        AssertKeptByTitle(title);
        Assert.Null(_dev.RejectUnsupportedAi(Listing(title), "AI: title: Graduate"));
        Assert.True(_dev.Fallback(Listing(title)).Relevant);
    }

    [Fact]
    public void GuardedTechProgramNotKeptByTitle()
    {
        var job = Listing("Technology Risk Graduate Program");
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
        Assert.Null(_dev.RejectUnsupportedAi(job, "AI: title: Graduate")); // v10: level proven, the AI decides
    }

    [Fact]
    public void DigitalMarketingGraduateNotKept()
    {
        var job = Listing("Digital Marketing Graduate");
        Assert.True(_dev.HardExclude(job).Excluded || _dev.Decide(job)?.Relevant != true);
    }

    [Fact]
    public void ItSupportTraineeshipExcluded() =>
        Assert.True(_dev.HardExclude(Listing("IT Support Traineeship")).Excluded);

    [Fact]
    public void SoftwareWordOverridesDiscipline()
    {
        var job = Listing("Graduate Embedded Software Engineer (Electrical)");
        Assert.False(_dev.HardExclude(job).Excluded);
        Assert.True(_dev.Decide(job)?.Relevant);
    }

    [Fact]
    public void NonSoftwareInternTitleNotRelevantByTitle()
    {
        var job = Listing("Electrical Engineering Intern");
        Assert.True(_intern.HardExclude(job).Excluded || _intern.Decide(job) is null);
        Assert.False(_intern.Fallback(job).Relevant);
    }

    [Fact]
    public void SoftwareInternTitleRelevantByTitle()
    {
        var job = Listing("Software Engineering Intern");
        Assert.False(_intern.HardExclude(job).Excluded);
        Assert.True(_intern.Decide(job)?.Relevant);
        Assert.True(_intern.Fallback(job).Relevant);
    }

    [Theory]
    [InlineData("Engineering Intern", "Assist with site inspections and drafting.", false)]
    [InlineData("Engineering Intern", "", false)] // empty summary: no software signal
    [InlineData("Engineering Intern", "Build web apps with React and Python.", true)] // software summary counts
    [InlineData("Summer Internship - Technology", "", false)] // no graduate/intake word, no software word
    public void InternshipFallbackNeedsSoftwareSignal(string title, string summary, bool relevant) =>
        Assert.Equal(relevant, _intern.Fallback(Listing(title, summary: summary)).Relevant);

    // --- Review fixes: tighter software / tech-program words ---

    [Theory]
    [InlineData("Graduate Engineer – Operational Technology (OT)")]
    [InlineData("Digital Data Analyst Graduate Program")]
    [InlineData("Business Intelligence Graduate – Technology")]
    [InlineData("Graduate Electrical Engineer – Digital Substations")]
    [InlineData("Commercial & Technology Graduate Program")]
    public void TechProgramWordsDontOverrideNonSoftwareTitle(string title)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.True(_dev.HardExclude(job).Excluded);
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
    }

    [Theory]
    [InlineData("Graduate Engineer – Make it Happen")] // lower-case "it" is a word, not IT
    [InlineData("Graduate Lab Tech")]                  // tech = technician
    [InlineData("Graduate Field Service Tech")]
    [InlineData("Graduate Reactor Operator")]          // "react" only as a whole word
    [InlineData("Trainee Clinical Coder")]             // health-records coding
    [InlineData("Graduate QA Officer")]                // QA alone is also manufacturing
    public void LookalikeTitlesNotKeptByTitle(string title)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
        Assert.Null(_dev.RejectUnsupportedAi(job, "AI: title: Graduate")); // v10: level proven, the AI decides
    }

    [Theory]
    [InlineData("Technology Graduates Program 2027")]
    [InlineData("IT Grads 2027")]
    [InlineData("Tech Graduate Program")]
    [InlineData("ICT Graduate Intake")]
    public void TechProgramVariantsKeptByTitle(string title)
    {
        Assert.True(DevRules.IsSoftwareTitle(title));
        AssertKeptByTitle(title);
    }

    // Each title matches the tech-program pattern and nothing else rejects it: only the guard stops the shortcut.
    [Theory]
    [InlineData("IT Audit Graduate Program")]
    [InlineData("Technology Risk Graduate Program")]
    [InlineData("Digital Consulting Graduate Program")]
    [InlineData("Technology Support Graduate Program")]
    public void GuardWordStopsTechProgramShortcut(string title)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.False(_dev.HardExclude(job).Excluded); // the guard alone sends it to the AI, it doesn't exclude
        Assert.Null(_dev.Decide(job));
        Assert.False(_dev.Fallback(job).Relevant);
    }

    [Fact]
    public void UnguardedSiblingIsKept() => Assert.True(DevRules.IsSoftwareTitle("IT Graduate Program"));

    [Fact]
    public void DigitalSalesGraduateProgramNotKept()
    {
        var job = Listing("Digital Sales Graduate Program"); // "sales" is also a non-software word, so it's excluded
        Assert.False(DevRules.IsSoftwareTitle(job.Title));
        Assert.True(_dev.HardExclude(job).Excluded);
    }

    // --- ProfileVersion 9: "AI" only in AI engineer/developer; more guard words (real SEEK dry-run titles) ---

    [Fact]
    public void AiBusinessAnalystHardExcluded()
    {
        const string title = "AI Business Analyst & Data Associate";
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.True(_dev.HardExclude(job).Excluded); // business analyst rule, no software word to override it
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
    }

    [Theory]
    [InlineData("Digital Communications Graduate")]
    [InlineData("Digital Media Graduate Program")]
    [InlineData("Technology Finance Graduate Program")]
    [InlineData("Digital Design Graduate")]
    [InlineData("People & Technology Graduate Program")]
    [InlineData("UX Design Graduate Program - Digital")]
    [InlineData("Digital Content Graduate")]
    [InlineData("Content Creator Graduate - Digital")]
    [InlineData("Graduate AI Specialist")]
    [InlineData("AI Graduate")]
    public void NonSoftwareDigitalStreamsNotKeptByTitle(string title)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
        Assert.Null(_dev.RejectUnsupportedAi(job, "AI: title: Graduate")); // v10: level proven, the AI decides
    }

    [Theory]
    [InlineData("Graduate AI Engineer")]
    [InlineData("AI & Automation Engineer Associate")]
    [InlineData("Junior AI Developer")]
    [InlineData("Sydney Water Graduate Program 2027 – Digital & Information Technology")]
    [InlineData("ICT Graduate")]
    [InlineData("Digital & Technology Graduate Intake")]
    public void SoftwareAndTechProgramTitlesStillKept(string title)
    {
        Assert.True(DevRules.IsSoftwareTitle(title));
        AssertKeptByTitle(title);
    }

    [Theory]
    [InlineData("Graduate AI Specialist", false)]
    [InlineData("AI Graduate", false)]
    [InlineData("Graduate AI/ML Engineer", true)] // still kept: "ml" is a software word
    [InlineData("Graduate Ai Engineer", true)]    // case-insensitive
    public void AiAloneIsNotASoftwareWord(string title, bool software) =>
        Assert.Equal(software, DevRules.IsSoftwareTitle(title));

    // --- Review fix: anchored guard words (real tech programs survive) and wider AI engineer pattern ---

    [Theory]
    [InlineData("Digital & Technology Graduate Program – Product Design & Engineering")]
    [InlineData("Technology Graduate Program (Systems Design)")]
    [InlineData("IT Graduate Program – Solution Designer")]
    [InlineData("Digital Graduate Program - Solution Design")]
    [InlineData("Telecommunications Technology Graduate")]
    [InlineData("ICT Graduate - Telecommunications")]
    [InlineData("Technology Graduate Program - Content Platforms")]
    public void AnchoredGuardWordsDontBlockTechPrograms(string title)
    {
        Assert.True(DevRules.IsSoftwareTitle(title));
        AssertKeptByTitle(title);
    }

    [Theory]
    [InlineData("Graduate AI Solutions Engineer")]
    [InlineData("Graduate AI Research Engineer")]
    [InlineData("Junior AI Automation Engineer")]
    [InlineData("AI and Automation Engineer Graduate")]
    [InlineData("Junior AI-Engineer")]
    [InlineData("Graduate Engineer - AI")]
    [InlineData("Generative AI Engineer Graduate")]
    [InlineData("Applied AI Engineer Graduate")]
    public void AiEngineerVariantsKeptByTitle(string title)
    {
        Assert.True(DevRules.IsSoftwareTitle(title));
        AssertKeptByTitle(title);
    }

    // --- ProfileVersion 10: "title:" evidence proves the level only; the AI judges whether it's software ---

    [Theory]
    [InlineData("2027 Graduate Program – Information Systems")]
    [InlineData("Cyber Security Graduate")]
    [InlineData("Graduate Program – Computing")]
    [InlineData("Graduate Solutions Engineer")]
    public void TitleEvidenceAcceptedWhenTitleHasEntryWord(string title)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title));
        Assert.False(_dev.HardExclude(job).Excluded);
        Assert.Null(_dev.Decide(job)); // the code doesn't keep it: the AI decides
        Assert.Null(_dev.RejectUnsupportedAi(job, "AI: title: Graduate"));
    }

    [Theory]
    [InlineData("Software Engineer", "AI: title: Software Engineer")]
    [InlineData("Backend Engineer", "AI: title: Backend Engineer")]
    [InlineData("Software Engineer", "AI: Title: Graduate")]   // the AI claims a word the title doesn't have
    [InlineData("Technology Summer Internship", "AI: title: Internship")] // intern words only count in the intern feed
    public void TitleEvidenceRejectedWithoutEntryWord(string title, string reason) =>
        Assert.NotNull(_dev.RejectUnsupportedAi(Listing(title), reason));

    [Theory]
    [InlineData("AI: title: Graduate")]
    [InlineData("AI: Title: Graduate")]  // case-insensitive
    [InlineData("AI: TITLE: Graduate")]
    [InlineData("AI: title:Graduate")]   // no space
    [InlineData("AI: title : Graduate")] // space before the colon
    [InlineData("title: Graduate")]      // no "AI:" prefix
    public void TitleEvidenceReasonVariantsAccepted(string reason) =>
        Assert.Null(_dev.RejectUnsupportedAi(Listing("2027 Graduate Program – Information Systems"), reason));

    [Theory]
    [InlineData("")]                                   // empty reason
    [InlineData("AI: ")]                               // prefix only
    [InlineData("AI: titled Graduate Program")]        // no colon: not a title: reason
    [InlineData("AI: Graduate Program in Sydney")]     // no evidence prefix at all
    [InlineData("AI: the title: Graduate")]            // title: must start the reason
    public void MalformedTitleReasonRejected(string reason) =>
        Assert.NotNull(_dev.RejectUnsupportedAi(Listing("2027 Graduate Program – Information Systems"), reason));

    [Theory]
    [InlineData("Junior Systems Engineer")]
    [InlineData("Associate Consultant")] // level proven; whether it's software relies on the AI saying no
    [InlineData("Trainee Analyst")]
    [InlineData("Entry Level Engineer")]
    [InlineData("Engineer 1")]
    public void OtherEntryWordsProveLevel(string title) =>
        Assert.Null(_dev.RejectUnsupportedAi(Listing(title), "AI: title: entry"));

    [Fact]
    public void InternFeedAcceptsTitleEvidenceForInternWords()
    {
        var job = Listing("Technology Summer Internship");
        Assert.False(DevRules.IsSoftwareTitle(job.Title));
        Assert.Null(_intern.Decide(job));
        Assert.Null(_intern.RejectUnsupportedAi(job, "AI: title: Internship"));
    }

    [Fact]
    public void InternFeedStillRejectsTitleEvidenceWithoutLevelWord() =>
        Assert.NotNull(_intern.RejectUnsupportedAi(Listing("Software Engineer"), "AI: title: Internship"));

    [Fact]
    public void QuoteChecksUnchangedForEntryTitles() =>
        // A graduate title doesn't rescue an invented quote: only "title:" reasons use the title.
        Assert.NotNull(_dev.RejectUnsupportedAi(
            Listing("Mainfreight Graduate Program", summary: "Join our logistics team."),
            "AI: junior: \"graduates welcome\""));

    // --- Intern feed: AI "relevant" answers skip the evidence check (the intern AI isn't asked for evidence) ---

    [Theory]
    [InlineData("Technology Summer Internship", "AI: Software internship stream in Sydney")]
    [InlineData("Summer Intern 2027", "AI: Software internship stream in Sydney")]
    [InlineData("Technology Summer Internship", "AI: looks like a good fit")]
    [InlineData("Summer Vacation Program - Technology", "AI: programming stream")]
    [InlineData("Industry Placement - IT", "AI: placement in the dev team")]
    [InlineData("Technology Summer Internship", "")]    // empty reason
    [InlineData("Summer Intern 2027", "AI: ")]          // prefix only
    public void InternFeedAcceptsFreeTextReasonForInternTitles(string title, string reason)
    {
        var job = Listing(title);
        Assert.False(DevRules.IsSoftwareTitle(title)); // not evidence by title: the new intern-word line accepts it
        Assert.Null(_intern.RejectUnsupportedAi(job, reason));
    }

    [Fact]
    public void InternFeedStillRejectsFreeTextWithoutInternWord() =>
        Assert.NotNull(_intern.RejectUnsupportedAi(Listing("Software Engineer"), "AI: Software internship stream in Sydney"));

    [Theory]
    [InlineData("Technology Summer Internship", "AI: Software internship stream in Sydney")] // intern words don't count here
    [InlineData("Software Engineer", "AI: looks junior")]
    [InlineData("Software Engineer", "AI: Software engineer role in Sydney")]
    [InlineData("Graduate Program", "AI: technology stream in Sydney")] // entry word, but no title:/asks:/junior: prefix
    [InlineData("Postgraduate Program", "AI: software stream")]
    public void JobsFeedRejectsFreeTextReason(string title, string reason) =>
        Assert.NotNull(_dev.RejectUnsupportedAi(Listing(title), reason));

    // --- "graduate" no longer matches inside undergraduate / postgraduate ---

    [Theory]
    [InlineData("Postgraduate Research Program - Information Systems")]
    [InlineData("Undergraduate Software Developer")]
    [InlineData("UNDERGRADUATE Software Developer")] // case-insensitive lookbehind
    [InlineData("Postgraduate Developer")]
    [InlineData("Post-graduate Developer")]
    [InlineData("Post Graduate Software Engineer")]
    [InlineData("Under-graduate Software Developer")]
    public void UnderAndPostgraduateDontProveLevel(string title)
    {
        var job = Listing(title);
        Assert.NotEqual(true, _dev.Decide(job)?.Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
        Assert.NotNull(_dev.RejectUnsupportedAi(job, "AI: title: graduate"));
        Assert.NotNull(_dev.RejectUnsupportedAi(job, "AI: title: Postgraduate"));
    }

    [Theory]
    [InlineData("Graduate Software Developer")]
    [InlineData("Software Developer - Graduate")]
    [InlineData("Graduate Program – Information Systems")]
    public void PlainGraduateStillProvesLevel(string title) =>
        Assert.Null(_dev.RejectUnsupportedAi(Listing(title), "AI: title: graduate"));

    [Fact]
    public void UndergraduateWithRealQuoteStillAccepted() =>
        Assert.Null(_dev.RejectUnsupportedAi(
            Listing("Undergraduate Software Developer", summary: "Requires 1-2 years of experience with C#."),
            "AI: asks: \"1-2 years\""));

    // --- End to end: senior titles with an entry word are hard-excluded before the evidence check ---

    [Theory]
    [InlineData("Associate Director - Technology", "AI: title: Associate")]
    [InlineData("Graduate Manager", "AI: title: Graduate")]
    public void SeniorTitlesWithEntryWordHardExcludedBeforeEvidence(string title, string reason)
    {
        var job = Listing(title);
        Assert.True(_dev.HardExclude(job).Excluded);
        Assert.Equal("rule: senior/lead title", _dev.HardExclude(job).Reason);
        // The evidence check alone would accept these (the entry word proves the level), so the hard exclude,
        // which FeedRunner applies first, is what keeps them out.
        Assert.Null(_dev.RejectUnsupportedAi(job, reason));
        Assert.False(Classify(_dev, job, (true, reason)).Relevant);
        Assert.False(_dev.Fallback(job).Relevant);
    }

    // Mirrors the per-listing order in FeedRunner: AI answer (or Fallback), then HardExclude, then RejectUnsupportedAi.
    private static (bool Relevant, string Reason) Classify(DevRules rules, JobListing job, (bool, string)? ai)
    {
        var (relevant, reason) = ai ?? rules.Fallback(job);
        if (relevant && rules.HardExclude(job) is { Excluded: true } hx) (relevant, reason) = (false, hx.Reason);
        if (relevant && ai is not null && rules.RejectUnsupportedAi(job, reason) is { } why) (relevant, reason) = (false, "rule: " + why);
        return (relevant, reason);
    }

    [Theory]
    [InlineData("Technology Summer Internship", "AI: Software internship stream in Sydney", true)]
    [InlineData("Senior Software Engineering Intern", "AI: Software internship", false)] // hard-excluded first
    public void InternFeedEndToEnd(string title, string reason, bool relevant) =>
        Assert.Equal(relevant, Classify(_intern, Listing(title), (true, reason)).Relevant);

    [Theory]
    [InlineData("Undergraduate Software Developer", "AI: title: graduate", false)]
    [InlineData("Graduate Software Developer", "AI: title: graduate", true)]
    [InlineData("Software Engineer", "AI: looks junior", false)]
    public void JobsFeedEndToEnd(string title, string reason, bool relevant) =>
        Assert.Equal(relevant, Classify(_dev, Listing(title), (true, reason)).Relevant);

    private void AssertKeptByTitle(string title)
    {
        var job = Listing(title);
        Assert.False(_dev.HardExclude(job).Excluded);
        Assert.True(_dev.PossiblyRelevant(job));
        Assert.True(_dev.Decide(job)?.Relevant);
    }
}
