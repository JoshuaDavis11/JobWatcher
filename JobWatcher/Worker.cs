namespace JobWatcher
{
    public class Worker(ILogger<Worker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            JobBoardClient jobBoardClient = new JobBoardClient();
            jobBoardClient.FetchJobBoardData();
        }
    }
}
