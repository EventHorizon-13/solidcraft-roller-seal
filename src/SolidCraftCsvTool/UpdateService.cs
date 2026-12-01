using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SolidCraftCsvTool;

internal sealed record UpdateTarget(string Os,string Architecture,IReadOnlyList<string> PackageNames,string PackageExtension,bool CanInstallInPlace)
{
    public static UpdateTarget Current
    {
        get
        {
            string os=RuntimeInformation.IsOSPlatform(OSPlatform.Windows)?"windows":
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX)?"macos":
                RuntimeInformation.IsOSPlatform(OSPlatform.Linux)?"linux":throw new PlatformNotSupportedException("此操作系统暂不支持软件更新。");
            string architecture=RuntimeInformation.ProcessArchitecture switch
            {
                System.Runtime.InteropServices.Architecture.X64=>"amd64",System.Runtime.InteropServices.Architecture.Arm64=>"arm64",
                _=>throw new PlatformNotSupportedException("仅支持 amd64 和 arm64 版本更新。")
            };
            string extension=os switch{"linux"=>".tar.gz",_=>".zip"};
            string[] names=os=="macos"
                ? [$"StandardRollerSeal-macos-universal{extension}",$"StandardRollerSeal-macos-{architecture}{extension}"]
                : [$"StandardRollerSeal-{os}-{architecture}{extension}"];
            return new(os,architecture,names,extension,os=="windows");
        }
    }
    public string DisplayName=>$"{Os}-{Architecture}";
}

internal sealed record AppRelease(Version Version, string Tag, string PageUrl, Uri PackageUrl, long PackageBytes, UpdateTarget Target);

internal static class UpdateService
{
    const string Repository="EventHorizon-13/solidcraft-roller-seal";
    static readonly Uri ReleasesApi=new($"https://api.github.com/repos/{Repository}/releases?per_page=100");
    static readonly Uri ReleasesPage=new($"https://github.com/{Repository}/releases");
    static readonly Uri PublicLatestPage=new($"{ReleasesPage}/latest");
    const long MaxPackageBytes = 600L * 1024 * 1024;
    static readonly HttpClient Client=CreateClient();

    static HttpClient CreateClient()
    {
        var client=new HttpClient{Timeout=TimeSpan.FromMinutes(15)};
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StandardRollerSeal",AppBuildInfo.Version));
        return client;
    }

    public static async Task<AppRelease> GetLatestAsync(CancellationToken token = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            return await GetLatestAsync(Client, UpdateTarget.Current, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("检查更新超时，请打开发布页手动查看或下载。");
        }
    }

    internal static async Task<AppRelease> GetLatestAsync(HttpClient client, UpdateTarget target, CancellationToken token = default, Version? currentVersion = null)
    {
        currentVersion ??= Version.Parse(AppBuildInfo.Version);
        AppRelease? publicRelease = null;
        try
        {
            publicRelease = await FromPublicReleaseAsync(client, target, token);
            // A newer public tag is sufficient to offer an update; an equal or older
            // redirect may be cached and must never short-circuit the release-list check.
            if (publicRelease != null && publicRelease.Version > currentVersion) return publicRelease;
        }
        catch (HttpRequestException)
        {
            // The REST feed can still identify the desktop release if the public page is unavailable.
        }

        using var request = FreshRequest(HttpMethod.Get, ReleasesApi);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new IOException("GitHub 暂时限制版本查询。请稍后重试，或打开发布页手动下载。");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var listed = FindLatest(json.RootElement, target, ReleasesUrl) ??
            throw new InvalidDataException("没有找到适用于当前平台的正式发布。");
        if (listed.Version < currentVersion)
            throw new IOException($"服务器返回旧版本 v{listed.Version}，无法确认是否已有新版本。请打开发布页查看。");
        return listed;
    }

    static HttpRequestMessage FreshRequest(HttpMethod method, Uri uri)
    {
        var builder = new UriBuilder(uri);
        string query = builder.Query.TrimStart('?');
        builder.Query = (query.Length == 0 ? "" : query + "&") + "_check=" + Guid.NewGuid().ToString("N");
        var request = new HttpRequestMessage(method, builder.Uri);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true, MaxAge = TimeSpan.Zero };
        request.Headers.Pragma.ParseAdd("no-cache");
        return request;
    }

    static async Task<AppRelease?> FromPublicReleaseAsync(HttpClient client, UpdateTarget target, CancellationToken token)
    {
        using var request = FreshRequest(HttpMethod.Get, PublicLatestPage);
        using var page = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        string prefix = ReleasesPage.AbsolutePath + "/tag/";
        // GitHub redirects /latest to a published, non-prerelease tag page.
        // Accept only redirects within this repository and desktop release tags.
        if (!page.IsSuccessStatusCode || page.RequestMessage?.RequestUri is not { } tagPage ||
            tagPage.Scheme != Uri.UriSchemeHttps || tagPage.Host != ReleasesPage.Host ||
            !tagPage.IsDefaultPort || tagPage.UserInfo.Length != 0 ||
            !tagPage.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        string tag = tagPage.AbsolutePath[prefix.Length..];
        if (!ReleaseTags.TryParseVersion(tag, out var version)) return null;
        foreach (string packageName in target.PackageNames)
        {
            var package = new Uri($"{ReleasesPage}/download/{tag}/{Uri.EscapeDataString(packageName)}");
            using var head = new HttpRequestMessage(HttpMethod.Head, package);
            using var asset = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, token);
            if (asset.IsSuccessStatusCode && asset.Content.Headers.ContentLength is > 0 and <= MaxPackageBytes)
                return new(version, tag, tagPage.AbsoluteUri, package, asset.Content.Headers.ContentLength.Value, target);
        }
        return null;
    }

    internal static AppRelease? FindLatest(JsonElement root,UpdateTarget target,string fallbackPage)
    {
        if(root.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("GitHub 发布列表格式不正确。");
        AppRelease? latest = null;
        foreach(var release in root.EnumerateArray())
        {
            if(release.TryGetProperty("draft",out var draft)&&draft.ValueKind==JsonValueKind.True)continue;
            if(release.TryGetProperty("prerelease",out var prerelease)&&prerelease.ValueKind==JsonValueKind.True)continue;
            string tag=release.GetProperty("tag_name").GetString()??"";
            if(!ReleaseTags.TryParseVersion(tag,out var version))continue;
            if(!release.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array)continue;
            JsonElement asset=default;
            foreach(string packageName in target.PackageNames)
            {
                asset=assets.EnumerateArray().FirstOrDefault(a=>string.Equals(a.GetProperty("name").GetString(),packageName,StringComparison.Ordinal));
                if(asset.ValueKind==JsonValueKind.Object)break;
            }
            if(asset.ValueKind!=JsonValueKind.Object)continue;
            string page=release.GetProperty("html_url").GetString()??fallbackPage;
            string url=asset.GetProperty("browser_download_url").GetString()??throw new InvalidDataException("当前平台安装包链接为空。");
            long bytes=asset.GetProperty("size").GetInt64();
            if(bytes<=0||bytes>MaxPackageBytes)throw new InvalidDataException("当前平台安装包大小超出安全范围。");
            if (latest == null || version > latest.Version)
                latest = new(version,tag,page,new Uri(url),bytes,target);
        }
        return latest;
    }

    public static bool IsNewer(AppRelease release)=>release.Version>Version.Parse(AppBuildInfo.Version);

    public static async Task<string> DownloadAndStageAsync(AppRelease release,IProgress<int>? progress=null,CancellationToken token=default)
    {
        string root=Path.Combine(Path.GetTempPath(),"StandardRollerSeal-Update",Guid.NewGuid().ToString("N"));
        string stage=Path.Combine(root,"package"),zip=Path.Combine(root,"update.zip");
        Directory.CreateDirectory(stage);
        try
        {
            using var response=await Client.GetAsync(release.PackageUrl,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            long? total=response.Content.Headers.ContentLength;
            if(total is <=0 or >MaxPackageBytes)throw new InvalidDataException("下载包大小异常。");
            await using(var input=await response.Content.ReadAsStreamAsync(token))
            await using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024,true))
            {
                byte[] buffer=new byte[1024*1024];long received=0;int previous=-1;
                while(true)
                {
                    int count=await input.ReadAsync(buffer,token);if(count==0)break;
                    received+=count;if(received>MaxPackageBytes)throw new InvalidDataException("下载包超过大小限制。");
                    await output.WriteAsync(buffer.AsMemory(0,count),token);
                    if(total.HasValue){int percent=(int)Math.Clamp(received*100/total.Value,0,100);if(percent!=previous){progress?.Report(percent);previous=percent;}}
                }
                await output.FlushAsync(token);
                if(total.HasValue&&received!=total.Value)throw new EndOfStreamException("Windows 安装包未完整下载。");
            }
            using(var archive=ZipFile.OpenRead(zip))
            {
                string prefix=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
                foreach(var entry in archive.Entries)
                {
                    string destination=Path.GetFullPath(Path.Combine(stage,entry.FullName.Replace('/',Path.DirectorySeparatorChar)));
                    if(!destination.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("更新包包含无效路径。");
                }
                ZipFile.ExtractToDirectory(zip,stage);
            }
            string stagedExe=Path.Combine(stage,AppBuildInfo.ProductName+".exe");
            if(!File.Exists(stagedExe))throw new InvalidDataException("更新包中找不到应用程序。");
            File.Delete(zip);
            return stage;
        }
        catch{try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}throw;}
    }

    public static void StartInstaller(string stage)
    {
        string exe=Environment.ProcessPath??throw new InvalidOperationException("找不到当前程序路径。");
        string target=Path.GetDirectoryName(exe)??throw new InvalidOperationException("找不到程序目录。");
        string stagedExe=Path.Combine(stage,AppBuildInfo.ProductName+".exe");
        var start=new ProcessStartInfo(stagedExe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=stage};
        start.ArgumentList.Add("--apply-update");start.ArgumentList.Add(Environment.ProcessId.ToString());start.ArgumentList.Add(target);start.ArgumentList.Add(stage);
        _=Process.Start(start)??throw new InvalidOperationException("无法启动更新程序。");
    }

    public static string ReleasesUrl=>ReleasesPage.ToString();
}

internal static class UpdateInstaller
{
    public static int Apply(string[] args)
    {
        if(args.Length!=4||!int.TryParse(args[1],out int parentPid))throw new ArgumentException("更新参数无效。");
        string target=Path.GetFullPath(args[2]),stage=Path.GetFullPath(args[3]);
        WaitForParent(parentPid);
        string expectedExe=AppBuildInfo.ProductName+".exe";
        string stagedExe=Path.Combine(stage,expectedExe);
        if(!File.Exists(stagedExe))throw new FileNotFoundException("更新包中缺少程序文件。",stagedExe);
        Directory.CreateDirectory(target);
        var files=Directory.GetFiles(stage,"*",SearchOption.AllDirectories)
            .OrderBy(path=>string.Equals(Path.GetFileName(path),expectedExe,StringComparison.OrdinalIgnoreCase)?1:0).ToArray();
        foreach(string source in files)
        {
            string relative=Path.GetRelativePath(stage,source);
            string destination=Path.GetFullPath(Path.Combine(target,relative));
            if(!destination.StartsWith(target.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件路径无效。");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source,destination,true);
        }
        string installedExe=Path.Combine(target,expectedExe);
        if(!File.Exists(installedExe))throw new IOException("更新后未找到程序文件。");
        int updaterPid=Environment.ProcessId;
        var start=new ProcessStartInfo(installedExe){UseShellExecute=false,WorkingDirectory=target};
        start.ArgumentList.Add("--cleanup-update");start.ArgumentList.Add(stage);start.ArgumentList.Add(updaterPid.ToString());
        _=Process.Start(start)??throw new InvalidOperationException("更新后无法重新打开程序。");
        return 0;
    }

    public static void CleanupStage(string[] args)
    {
        if(args.Length!=3||!int.TryParse(args[2],out int updaterPid))return;
        WaitForParent(updaterPid);
        try{Directory.Delete(Path.GetFullPath(args[1]),true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }

    static void WaitForParent(int pid)
    {
        try
        {
            using var process=Process.GetProcessById(pid);
            if(!process.WaitForExit(180000))throw new TimeoutException("等待旧程序退出超时，请手动关闭旧程序后重试。");
        }
        catch(ArgumentException){/* already exited */}
    }
}
