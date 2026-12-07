using static JobWatcher.Backup.Tests.TestData;

namespace JobWatcher.Backup.Tests;

public class FiltersTests
{
    [Theory]
    [InlineData("Horsley Park, NSW, Australia", true)]        // suburb counts as Sydney
    [InlineData("Australia", true)]                           // national program kept
    [InlineData("Port Melbourne, VIC", false)]
    [InlineData("Campbelltown, NSW", true)]
    [InlineData("Narellan, New South Wales", true)]
    [InlineData("3 Locations", true)]                         // unresolved multi-site passed to AI
    [InlineData("Wollongong, New South Wales, Australia", false)]
    [InlineData("Gosford, NSW", false)]                       // Central Coast
    [InlineData("Auburn, NSW, AU, 2144", true)]               // Sydney postcode
    [InlineData("Oran Park, NSW, AU, 2570", true)]            // Macarthur postcode
    [InlineData("Hamilton, NSW, AU, 2303", false)]            // Newcastle postcode
    [InlineData("Port Melbourne / Sydney, Australia", true)]  // multi-site incl. Sydney
    [InlineData("Port Melbourne / Derrimut, Australia", false)]
    [InlineData("South Grafton, NSW, AU, 2460", false)]       // regional NSW
    public void InSydneyArea(string location, bool expected) =>
        Assert.Equal(expected, Filters.InSydneyArea(Listing("t", location)));

    [Fact]
    public void UnknownNswSuburbGoesToAi() =>
        Assert.Equal(LocationVerdict.Unknown, Filters.SydneyVerdict(Listing("t", "Somewhere Unknown, New South Wales")));

    [Theory]
    [InlineData("Datacenter IT Technician Trainee (6 months)", "Sydney")]
    [InlineData("Data Centre Technician - Trainee Program (Australia)", "Australia")]
    [InlineData("Data Center IT Operations Technician, Data Center Operations", "Sydney")]
    [InlineData("Telecommunications (Operational Technology) Apprentice", "Sydney")]
    [InlineData("IT Support Technician - Onsite", "Sydney")]
    [InlineData("Junior Network Technician", "Sydney")]
    public void StrictRuleKeepsItSideRoles(string title, string location) =>
        Assert.True(Filters.StrictRule(Listing(title, location)).Relevant);

    [Theory]
    [InlineData("Data Center Technical Operations Engineer, SYD - East DCEO", "Sydney")] // facilities
    [InlineData("Data Center Engineering Operations Trainee", "Sydney")]
    [InlineData("Critical Environment Technician (Business Hours)", "Eastern Creek")]
    [InlineData("Facility Operations Center Eng, Facility Operations Center (FOC)", "Sydney")]
    [InlineData("Data Center Security Specialist, Non Traditional Environment (NTE)", "Sydney")]
    [InlineData("Trainee Driver", "Sydney")]
    [InlineData("Signal Electrician Apprentice", "Sydney")]
    [InlineData("Service Desk Analyst - Contact Centre", "Sydney")]
    [InlineData("Senior Data Center Support Services Technician", "Sydney")]
    [InlineData("Logistics Specialist, Data Center Operations, SYD InfraOps", "Sydney")]
    [InlineData("Software Development Engineer, Data Center Life Cycle (DCLC)", "Sydney")]
    public void StrictRuleDropsUnwantedRoles(string title, string location) =>
        Assert.False(Filters.StrictRule(Listing(title, location)).Relevant);

    [Theory]
    [InlineData("NW Deployment Build Lead, Global Network Delivery", "Sydney", true)]
    [InlineData("Senior Data Center Support Services Technician", "North Ryde", true)]
    [InlineData("Data Center Technical Operations Engineer", "Sydney", true)]
    [InlineData("Desktop Support Engineer - Sydney", "Sydney", false)]
    [InlineData("Datacenter IT Technician Trainee (6 months)", "Sydney", false)]
    public void HardExclude(string title, string location, bool excluded) =>
        Assert.Equal(excluded, Filters.HardExclude(Listing(title, location)).Excluded);

    [Fact]
    public void SpellingVariantsTreatedAsSameTitle() =>
        Assert.True(Filters.TitleSimilarity("Datacenter IT Technician Trainee (6 months)", "Data Center IT Technician Trainee") >= 0.75);
}
