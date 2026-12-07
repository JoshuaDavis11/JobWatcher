using System.Net;

namespace JobWatcher.Backup.Tests;

/// <summary>
/// Serves saved JSON from Fixtures/ instead of the network. Any request whose URL doesn't match a
/// registered route fails the test, so a source can never reach a live site from a test.
/// </summary>
internal sealed class FixtureHandler : HttpMessageHandler
{
    private readonly List<(string UrlContains, string File)> _routes = [];
    public List<HttpRequestMessage> Requests { get; } = [];

    public FixtureHandler Route(string urlContains, string fixtureFile)
    {
        _routes.Add((urlContains, fixtureFile));
        return this;
    }

    public HttpClient Client() => new(this);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var url = request.RequestUri!.ToString();
        var route = _routes.FirstOrDefault(r => url.Contains(r.UrlContains, StringComparison.Ordinal));
        if (route.File is null)
            throw new InvalidOperationException($"No fixture for {request.Method} {url}. Tests must not make live HTTP calls.");

        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", route.File));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        });
    }
}
