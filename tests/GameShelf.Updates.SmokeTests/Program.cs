using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameShelf.App.Updates;

var root = Path.Combine(Path.GetTempPath(), "GameShelf-updates-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    await CheckReleaseSelectionAsync();
    await CheckDownloadAndHandoffAsync();
    await CheckCorruptAndOversizedAsync();
    await CheckCancellationAsync();
    CheckInstallTargetDetection();
    CheckInstallerMarker();
    Console.WriteLine("PASS: stable numeric release selection, pinned assets, bounded streamed checksum download, cancellation, tamper refusal, and default install target detection.");
}
finally { Directory.Delete(root, recursive: true); }

async Task CheckReleaseSelectionAsync()
{
    var handler = new FixtureHandler();
    handler.Json = ReleaseJson("v1.2.0");
    using var service = new UpdateService(new HttpClient(handler), Path.Combine(root, "check"), new Version(1, 1, 9));
    var release = await service.CheckAsync();
    Require(release is not null && release.Version == new Version(1, 2, 0), "Newer stable numeric version was not selected.");
    Require(release!.Tag == "v1.2.0" && release.InstallerAssetName == "GameShelf-1.2.0-win-x64-Setup.exe"
        && release.InstallerUri.AbsoluteUri == "https://github.com/StarlessNight13/game-shelf/releases/download/v1.2.0/GameShelf-1.2.0-win-x64-Setup.exe",
        "Asset URL/name was not pinned to the validated release tag.");
    handler.Json = ReleaseJson("v1.1.9");
    Require(await service.CheckAsync() is null, "Older release was reported as an update.");
    var equalHandler = new FixtureHandler { Json = ReleaseJson("v1.2.0") };
    using var equalService = new UpdateService(new HttpClient(equalHandler), Path.Combine(root, "equal"), new Version(1, 2, 0, 0));
    Require(await equalService.CheckAsync() is null, "Assembly revision caused identical three-part version to appear newer.");
    equalHandler.Json = ReleaseJson("v1.1.9");
    Require(await equalService.CheckAsync() is null, "Older release was reported as an update.");
    var patchHandler = new FixtureHandler { Json = ReleaseJson("v1.0.10") };
    using var patchService = new UpdateService(new HttpClient(patchHandler), Path.Combine(root, "patch"), new Version(1, 0, 9, 0));
    Require((await patchService.CheckAsync())?.Version == new Version(1, 0, 10), "Numeric patch version ordering was incorrect.");
    handler.Json = ReleaseJson("v1.2.0", prerelease: true);
    await RejectAsync<InvalidDataException>(() => service.CheckAsync());
    handler.Json = ReleaseJson("v1.2.0", draft: true);
    await RejectAsync<InvalidDataException>(() => service.CheckAsync());
    handler.Json = ReleaseJson("v1.2.0-evil");
    await RejectAsync<InvalidDataException>(() => service.CheckAsync());
    handler.Json = ReleaseJson("v1.2.0", includeChecksum: false);
    await RejectAsync<InvalidDataException>(() => service.CheckAsync());
    Require(handler.Requests.All(uri => uri == "https://api.github.com/repos/StarlessNight13/game-shelf/releases/latest"),
        "Release metadata caused an untrusted URL request.");
    handler.RedirectApiTo = new Uri("https://example.invalid/releases/latest");
    var before = handler.Requests.Count;
    await RejectAsync<InvalidDataException>(() => service.CheckAsync());
    Require(handler.Requests.Count == before + 1, "A rejected metadata redirect was requested before host validation.");
}

async Task CheckDownloadAndHandoffAsync()
{
    var payload = Encoding.UTF8.GetBytes("owned inert installer bytes " + UpdateService.SilentUpdateCapabilityMarker);
    var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    var handler = new FixtureHandler { Json = ReleaseJson("v1.2.0"), Payload = payload, Checksum = hash };
    using var service = new UpdateService(new HttpClient(handler), Path.Combine(root, "good"), new Version(1, 1, 0));
    var release = (await service.CheckAsync())!;
    var reports = new List<double>();
    var staged = await service.DownloadAsync(release, new InlineProgress(reports.Add));
    Require(File.ReadAllBytes(staged.Path).SequenceEqual(payload) && staged.Length == payload.Length, "Staged payload differs.");
    Require(reports.Count > 0 && reports[^1] == 1, "Download progress did not reach completion.");
    Require(handler.Requests.Contains(release.InstallerUri.AbsoluteUri)
        && handler.Requests.Contains(release.InstallerUri.AbsoluteUri + ".sha256"), "Download did not use the pinned URLs.");

    var target = new InstallTarget(Path.Combine(root, "installed"));
    var starter = new RecordingStarter { Result = true };
    Require(InstallerHandoff.Start(staged, target, starter), "Valid handoff was refused.");
    Require(starter.Calls == 1 && starter.Installer == staged.Path && starter.Target == target.Directory
        && starter.Silent && starter.RestartAfterInstall,
        "Handoff did not dispatch the trusted restart switch and selected directory.");
    var startInfo = WindowsInstallerProcessStarter.CreateStartInfo(staged.Path, target.Directory, silent: true, restartAfterInstall: true);
    Require(startInfo.FileName == staged.Path && startInfo.UseShellExecute
        && startInfo.ArgumentList.Contains("/VERYSILENT") && startInfo.ArgumentList.Contains("/SUPPRESSMSGBOXES")
        && startInfo.ArgumentList.Contains("/SP-") && startInfo.ArgumentList.Contains("/NORESTART")
        && startInfo.ArgumentList.Contains("/RESTARTAPP=1") && startInfo.ArgumentList.Contains("/DIR=" + target.Directory)
        && startInfo.ArgumentList.Contains("/LOG=" + Path.ChangeExtension(staged.Path, ".install.log")),
        "The production handoff must hide Setup, prohibit PC reboot, log failures, and request app restart in the exact directory.");
    await File.WriteAllTextAsync(staged.Path, "tampered");
    starter = new RecordingStarter { Result = true };
    Require(!InstallerHandoff.Start(staged, target, starter) && starter.Calls == 0,
        "Tampered staged installer reached the process starter.");
    service.Discard(staged);
    Require(!File.Exists(staged.Path), "Discard did not remove its completed staged installer.");

    var oldPayload = Encoding.UTF8.GetBytes("Game Shelf Setup (Updater Restart Support)");
    var oldHandler = new FixtureHandler { Json = ReleaseJson("v1.3.0"), Payload = oldPayload,
        Checksum = Convert.ToHexString(SHA256.HashData(oldPayload)) };
    using var oldService = new UpdateService(new HttpClient(oldHandler), Path.Combine(root, "old-setup"), new Version(1, 2, 0));
    var oldRelease = (await oldService.CheckAsync())!;
    var oldStaged = await oldService.DownloadAsync(oldRelease);
    starter = new RecordingStarter { Result = true };
    Require(!oldStaged.SupportsSilentUpdate && oldStaged.SupportsAutomaticRestart
        && InstallerHandoff.Start(oldStaged, target, starter)
        && starter.Calls == 1 && !starter.Silent && starter.RestartAfterInstall,
        "A restart-only installer must open visibly and request an app restart.");
    var visible = WindowsInstallerProcessStarter.CreateStartInfo(oldStaged.Path, target.Directory, silent: false, restartAfterInstall: false);
    Require(!visible.ArgumentList.Any(argument => argument is "/VERYSILENT" or "/SILENT" or "/SUPPRESSMSGBOXES" or "/SP-")
        && visible.ArgumentList.Contains("/NORESTART") && visible.ArgumentList.Contains("/DIR=" + target.Directory)
        && !visible.ArgumentList.Contains("/RESTARTAPP=1"),
        "The visible fallback must show Setup and its messages in the exact install directory.");
    await File.WriteAllTextAsync(oldStaged.Path, "tampered");
    starter = new RecordingStarter { Result = true };
    Require(!InstallerHandoff.Start(oldStaged, target, starter) && starter.Calls == 0,
        "A tampered visible installer reached the process starter.");

    var plainPayload = Encoding.UTF8.GetBytes("owned inert installer without markers");
    var plainHandler = new FixtureHandler { Json = ReleaseJson("v1.4.0"), Payload = plainPayload,
        Checksum = Convert.ToHexString(SHA256.HashData(plainPayload)) };
    using var plainService = new UpdateService(new HttpClient(plainHandler), Path.Combine(root, "plain-setup"), new Version(1, 3, 0));
    var plainStaged = await plainService.DownloadAsync((await plainService.CheckAsync())!);
    starter = new RecordingStarter { Result = true };
    Require(InstallerHandoff.Start(plainStaged, target, starter) && !starter.Silent && !starter.RestartAfterInstall,
        "An installer without capability markers must open visibly without a restart request.");
}

void CheckInstallerMarker()
{
    const string key = "VersionInfoDescription=";
    var description = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "GameShelf.iss"))
        .Single(line => line.StartsWith(key, StringComparison.Ordinal))[key.Length..];
    Require(description == UpdateService.SilentUpdateCapabilityMarker
        && description.Length <= UpdateService.MaximumInstallerMarkerLength,
        "The packaged silent-update marker must match the updater and fit Inno Setup's 60-character field.");
}

async Task CheckCorruptAndOversizedAsync()
{
    var payload = Encoding.UTF8.GetBytes("fixture");
    var handler = new FixtureHandler { Json = ReleaseJson("v2.0.0"), Payload = payload, Checksum = new string('0', 64) };
    using var service = new UpdateService(new HttpClient(handler), Path.Combine(root, "bad-hash"), new Version(1, 0, 0));
    var release = (await service.CheckAsync())!;
    await RejectAsync<InvalidDataException>(() => service.DownloadAsync(release));
    Require(!Directory.Exists(Path.Combine(root, "bad-hash")) || !Directory.EnumerateFiles(Path.Combine(root, "bad-hash"), "*.exe", SearchOption.AllDirectories).Any(),
        "Checksum failure left an executable staged.");

    handler = new FixtureHandler { Json = ReleaseJson("v2.0.0"), Payload = payload, Checksum = Convert.ToHexString(SHA256.HashData(payload)), Oversized = true };
    using var oversizedService = new UpdateService(new HttpClient(handler), Path.Combine(root, "oversized"), new Version(1, 0, 0));
    release = (await oversizedService.CheckAsync())!;
    await RejectAsync<InvalidDataException>(() => oversizedService.DownloadAsync(release));
}

async Task CheckCancellationAsync()
{
    var handler = new FixtureHandler { Json = ReleaseJson("v2.0.0"), Payload = Encoding.UTF8.GetBytes("fixture"), Checksum = new string('a', 64), BlockInstaller = true };
    using var service = new UpdateService(new HttpClient(handler), Path.Combine(root, "cancel"), new Version(1, 0, 0));
    var release = (await service.CheckAsync())!;
    using var cancellation = new CancellationTokenSource();
    var pending = service.DownloadAsync(release, cancellationToken: cancellation.Token);
    await handler.InstallerRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
    cancellation.Cancel();
    await RejectAsync<OperationCanceledException>(() => pending);
    Require(!Directory.EnumerateFiles(Path.Combine(root, "cancel"), "*.exe", SearchOption.AllDirectories).Any(),
        "Cancelled download left a staged installer.");

    handler = new FixtureHandler { Json = ReleaseJson("v2.1.0"), Payload = Encoding.UTF8.GetBytes("fixture"),
        Checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("fixture"))), StallBody = true };
    using var timeoutService = new UpdateService(new HttpClient(handler), Path.Combine(root, "timeout"), new Version(1, 0, 0), TimeSpan.FromMilliseconds(100));
    release = (await timeoutService.CheckAsync())!;
    await RejectAsync<OperationCanceledException>(() => timeoutService.DownloadAsync(release));
    Require(!Directory.EnumerateFiles(Path.Combine(root, "timeout"), "*.exe", SearchOption.AllDirectories).Any(),
        "Timed out body transfer left a staged installer.");
}

void CheckInstallTargetDetection()
{
    if (!OperatingSystem.IsWindows())
    {
        Require(InstallTarget.TryDetect(Path.Combine(root, "Programs", "GameShelf", "GameShelf.App.exe"), root) is null,
            "Non-Windows environment unexpectedly enabled installer handoff.");
        return;
    }
    var local = Path.Combine(root, "LocalAppData");
    var installed = Path.Combine(local, "Programs", "GameShelf", "GameShelf.App.exe");
    Require(InstallTarget.TryDetect(installed, local) is not null, "Default installed path was not detected.");
    Require(InstallTarget.TryDetect(Path.Combine(root, "Portable", "GameShelf.App.exe"), local) is null,
        "Portable path was treated as an installed deployment.");
}

static string ReleaseJson(string tag, bool draft = false, bool prerelease = false, bool includeChecksum = true)
{
    var version = tag.StartsWith('v') ? tag[1..] : tag;
    var expected = $"GameShelf-{version}-win-x64-Setup.exe";
    var assets = new List<object> { new { name = expected, size = 7, browser_download_url = "https://evil.example/run.exe" } };
    if (includeChecksum) assets.Add(new { name = expected + ".sha256", size = 80, browser_download_url = "http://evil.example/check" });
    return JsonSerializer.Serialize(new { tag_name = tag, draft, prerelease, assets });
}

static async Task RejectAsync<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

sealed class FixtureHandler : HttpMessageHandler
{
    internal string Json { get; set; } = "{}";
    internal byte[] Payload { get; set; } = [];
    internal string Checksum { get; set; } = "";
    internal bool Oversized { get; set; }
    internal bool BlockInstaller { get; set; }
    internal bool StallBody { get; set; }
    internal Uri? RedirectApiTo { get; set; }
    internal List<string> Requests { get; } = [];
    internal TaskCompletionSource InstallerRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!.AbsoluteUri;
        Requests.Add(uri);
        if (uri.EndsWith("/releases/latest", StringComparison.Ordinal))
        {
            if (RedirectApiTo is not null)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = RedirectApiTo;
                return redirect;
            }
            return Response(new StringContent(Json, Encoding.UTF8, "application/json"));
        }
        if (uri.EndsWith(".exe.sha256", StringComparison.Ordinal))
        {
            var name = Path.GetFileName(uri[..^7]);
            return Response(new StringContent($"{Checksum}  {name}\n", Encoding.ASCII));
        }
        if (uri.EndsWith(".exe", StringComparison.Ordinal))
        {
            InstallerRequested.TrySetResult();
            if (BlockInstaller) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (StallBody) return Response(new StallingContent());
            var response = Response(new ByteArrayContent(Payload));
            if (Oversized) response.Content.Headers.ContentLength = UpdateService.MaximumInstallerBytes + 1;
            return response;
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Response(HttpContent content) => new(HttpStatusCode.OK) { Content = content };
}

sealed class StallingContent : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.CompletedTask;
    protected override bool TryComputeLength(out long length) { length = 0; return false; }
    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new StallingStream());
}

sealed class StallingStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class InlineProgress(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}

sealed class RecordingStarter : IInstallerProcessStarter
{
    internal int Calls { get; private set; }
    internal string? Installer { get; private set; }
    internal string? Target { get; private set; }
    internal bool Silent { get; private set; }
    internal bool RestartAfterInstall { get; private set; }
    internal bool Result { get; init; }
    public bool Start(string installerPath, string targetDirectory, bool silent, bool restartAfterInstall)
    {
        Calls++;
        Installer = installerPath;
        Target = targetDirectory;
        Silent = silent;
        RestartAfterInstall = restartAfterInstall;
        return Result;
    }
}

