using JobWatcher.Backup.Sources;

namespace JobWatcher.Backup;

/// <summary>
/// Which sites to watch and what to search for. Edit this file to add/remove employers.
/// Searches are deliberately broad and use several spellings; the filters + AI decide relevance.
/// </summary>
public static class Config
{
    public static IReadOnlyList<IJobSource> Sources() =>
    [
        new AmazonJobsSource(["datacenter", "data center", "data centre", "trainee", "technician"]),
        new OracleSource(["Sydney", "Australia", "data centre technician trainee"]),
        new TransportNswSource(["apprentice", "apprenticeship", "trainee", "traineeship", "telecommunications",
                                "expression of interest", "intake", "cadet", "graduate"]),
        new SmartRecruitersSource("NEXTDC", "NEXTDC", "NEXTDC"),
        new WorkableSource("CDC", "cdc-data-centres", "CDC Data Centres"),
        new WorkableSource("Datacom", "datacom1", "Datacom"),
        new WorkdaySource("Equinix", "equinix.wd1.myworkdayjobs.com", "equinix", "External", "Equinix",
                          ["Sydney", "Australia"]),
    ];
}
