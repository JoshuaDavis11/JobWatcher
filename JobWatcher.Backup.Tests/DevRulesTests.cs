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
}
