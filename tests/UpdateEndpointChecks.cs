using System.Net;
using SolidCraftCsvTool;

internal static class UpdateEndpointChecks
{
    const string Releases = "https://github.com/EventHorizon-13/solidcraft-roller-seal/releases";
    const string Tag = "v2.6.2";
    const long Size = 140_000_000;

    public static async Task RunAsync(UpdateTarget x64)
    {
        var arm64 = x64 with { Architecture = "arm64", PackageNames = ["StandardRollerSeal-windows-arm64.zip"] };
        foreach (var target in new[] { x64, arm64 })
        {
            string package = $"{Releases}/download/{Tag}/{target.PackageNames.Single()}";
            using var client = new HttpClient(new Callback(request =>
            {
                if (request.RequestUri?.AbsoluteUri == Releases + "/latest" && request.Method == HttpMethod.Get)
                    return Latest(Tag);
                if (request.RequestUri?.AbsoluteUri == package && request.Method == HttpMethod.Head)
                {
                    var asset = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
                    asset.Content.Headers.ContentLength = Size;
                    return asset;
                }
                throw new InvalidOperationException("The normal public release lookup must not use the REST API or download the package.");
            }));
            var found = await UpdateService.GetLatestAsync(client, target);
            if (found.Tag != Tag || found.PackageUrl.AbsoluteUri != package || found.PackageBytes != Size)
                throw new InvalidOperationException("Public lookup selected the wrong package.");
        }

        using (var client = new HttpClient(new Callback(request =>
            request.RequestUri?.Host == "api.github.com"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                    [
                      {"tag_name":"web-8.0","assets":[]},
                      {"tag_name":"v2.7.0","prerelease":true,"assets":[]},
                      {"tag_name":"v2.6.1","html_url":"https://github.com/EventHorizon-13/solidcraft-roller-seal/releases/tag/v2.6.1",
                       "assets":[{"name":"StandardRollerSeal-windows-amd64.zip","size":140000000,
                        "browser_download_url":"https://github.com/EventHorizon-13/solidcraft-roller-seal/releases/download/v2.6.1/StandardRollerSeal-windows-amd64.zip"}]}
                    ]
                    """) }
                : request.Method == HttpMethod.Get ? Latest("web-8.0") : throw new InvalidOperationException("Web release probed as a desktop package."))))
        {
            if ((await UpdateService.GetLatestAsync(client, x64)).Tag != "v2.6.1")
                throw new InvalidOperationException("Web Latest hid the desktop release.");
        }

        foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests })
        {
            using var client = new HttpClient(new Callback(request =>
                request.RequestUri?.Host == "api.github.com"
                    ? new HttpResponseMessage(status)
                    : new HttpResponseMessage(HttpStatusCode.NotFound)));
            try
            {
                await UpdateService.GetLatestAsync(client, x64);
                throw new InvalidOperationException("A rate-limited lookup was treated as success.");
            }
            catch (IOException e) when (e.Message.Contains("打开发布页")) { }
        }
        Console.WriteLine("PASS: public desktop release lookup, x64 and ARM64 package verification, Web Latest fallback and 403/429 download guidance.");
    }

    static HttpResponseMessage Latest(string tag) => new(HttpStatusCode.OK)
    {
        RequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Releases}/tag/{tag}")
    };

    sealed class Callback(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
