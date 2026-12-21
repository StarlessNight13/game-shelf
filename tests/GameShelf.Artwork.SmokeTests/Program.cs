using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;
using GameShelf.App.Presentation;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;

internal static class Program
{
    private static readonly Uri ImageUrl = new("https://cdn2.steamgriddb.com/grid/fixture.png");
    private static readonly string TestKey = new('a', 32); // Synthetic credential, never a real account token.
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--check-credential", var target])
            return new WindowsArtworkKeyStore(target).Read() == TestKey ? 0 : 1;
        if (args is ["--prepare-capture", var directory])
        {
            PrepareCaptureAsync(directory).GetAwaiter().GetResult();
            Console.WriteLine("Owned synthetic cover/spine fixtures prepared.");
            return 0;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
        var exitCode = 0;
        app.Startup += async (_, _) =>
        {
            var root = Path.Combine(Path.GetTempPath(), "GameShelf-artwork-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await CheckHttpAsync();
                await CheckCacheAsync(root);
                await CheckCredentialsAsync();
                CheckMatching();
                await CheckAutomaticAsync(root);
                if (args.Contains("--background", StringComparer.Ordinal))
                    Console.WriteLine("PASS: background artwork HTTP/cache/credentials/matching/automatic jobs. SKIP: connection dialog and picker interaction checks.");
                else
                {
                    await CheckSettingsConnectionAsync(root);
                    await CheckPickerAsync(root);
                    Console.WriteLine("Artwork HTTP, matching/ranking, automatic jobs, shared credentials/restart, manual priority, suspension, cache/offline and picker checks passed.");
                }
            }
            catch (Exception exception) { Console.Error.WriteLine(exception.GetType().Name + ": " + exception.Message); exitCode = 1; }
            finally { Directory.Delete(root, true); app.Shutdown(exitCode); }
        };
        app.Run();
        return exitCode;
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
    { try { await action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    private static HttpResponseMessage Image(byte[] bytes) { var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }; r.Content.Headers.ContentType = new("image/png"); return r; }

    private static async Task CheckHttpAsync()
    {
        var handler = new FixtureHandler();
        using var http = new HttpClient(handler);
        var client = new SteamGridDbClient(http, () => TestKey);
        handler.Respond = (request, _) =>
        {
            Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == TestKey, "API auth header missing.");
            Check(!request.RequestUri!.Query.Contains(TestKey), "Credential in query.");
            Check(request.RequestUri.AbsolutePath.EndsWith("A%2FB%20%26%20C", StringComparison.Ordinal), "Search must URL-encode untrusted titles.");
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":12,\"name\":\"Fixture title\"}]}"));
        };
        Check((await client.SearchAsync("A/B & C")).Single().Id == 12, "Search parse failed.");
        handler.Respond = (request, _) =>
        {
            Check(request.RequestUri!.Query.Contains("600x900") && request.RequestUri.Query.Contains("types=static"), "Portrait/static filter missing.");
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\",\"author\":{\"name\":\"Fixture author\"}},{\"id\":2,\"width\":900,\"height\":600,\"url\":\"https://cdn2.steamgriddb.com/grid/landscape.png\"},{\"id\":3,\"width\":600,\"height\":900,\"url\":\"https://example.org/untrusted.png\"}]}"));
        };
        Check((await client.GetPortraitsAsync(12)).Single().Id == 1, "Unsafe/landscape candidates must be omitted.");
        var bytes = CreateImage(120, 180, 0);
        handler.Respond = (request, _) =>
        {
            Check(request.Headers.Authorization is null, "Credential leaked to image host.");
            return Task.FromResult(Image(bytes));
        };
        Check((await client.DownloadAsync(ImageUrl)).SequenceEqual(bytes), "Download changed bytes.");
        foreach (var url in new[] { "http://cdn2.steamgriddb.com/grid/a", "https://cdn2.steamgriddb.com.evil.org/a", "https://localhost/a", "file:///C:/a", "https://cdn2.steamgriddb.com:444/a", "https://user@cdn2.steamgriddb.com/a" })
            await ExpectAsync<ArtworkRequestException>(() => client.DownloadAsync(new Uri(url)));
        handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        handler.Respond = (_, _) => Task.FromResult(Json("{\"success\":false,\"data\":[]}"));
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        handler.Respond = (_, _) => Task.FromResult(Json("not json"));
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        handler.Respond = (_, _) => Task.FromResult(Image(new byte[ArtworkImage.MaximumBytes + 1]));
        await ExpectAsync<ArtworkRequestException>(() => client.DownloadAsync(ImageUrl));
        handler.Respond = (_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnseekableStream(new byte[ArtworkImage.MaximumBytes + 1])) };
            response.Content.Headers.ContentType = new("image/png");
            return Task.FromResult(response);
        };
        await ExpectAsync<ArtworkRequestException>(() => client.DownloadAsync(ImageUrl));
        handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://example.org") } });
        await ExpectAsync<ArtworkRequestException>(() => client.DownloadAsync(ImageUrl));
        handler.Respond = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return Json("{}"); };
        using (var cancel = new CancellationTokenSource(50)) await ExpectAsync<OperationCanceledException>(() => client.SearchAsync("fixture", cancel.Token));
        handler.Respond = (_, _) => throw new TaskCanceledException();
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        handler.Respond = (_, _) => throw new HttpRequestException("Private transport details should not appear");
        try { await client.SearchAsync("fixture"); } catch (ArtworkRequestException exception) { Check(!exception.Message.Contains("Private"), "Transport details leaked."); }
        handler.Respond = (_, _) => { var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests); r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60)); return Task.FromResult(r); };
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        var count = handler.Count;
        await ExpectAsync<ArtworkRequestException>(() => client.SearchAsync("fixture"));
        Check(handler.Count == count, "Retry-After must suppress immediate requests.");
        using var noKeyHttp = new HttpClient(new FixtureHandler { Respond = (_, _) => throw new InvalidOperationException("No key must not send HTTP.") });
        await ExpectAsync<ArtworkRequestException>(() => new SteamGridDbClient(noKeyHttp, () => null).SearchAsync("fixture"));
    }

    private static async Task CheckCacheAsync(string root)
    {
        var cache = new ArtworkCache(root);
        var bytes = CreateImage(600, 900, 0);
        var spine = CreateImage(100, 860, 1);
        const string id = "steam:12/../../untrusted";
        var candidate = new ArtworkCandidate(1, ImageUrl, 600, 900, "Fixture author");
        await cache.SaveAsync(id, ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop, candidate);
        await cache.SaveAsync(id, ArtworkFace.Spine, spine, ArtworkFit.Fit);
        var saved = await new ArtworkCache(root).LoadAsync(id); // No HTTP client exists on this path.
        Check(saved is { Cover.Image.IsFrozen: true, Spine.Image.IsFrozen: true, HasError: false }, "Offline reload failed.");
        Check(saved.Cover!.Selection.GridId == 1 && saved.Spine!.Selection.Fit == ArtworkFit.Fit, "Attribution/fit persistence failed.");
        Check(Directory.GetDirectories(root).Length == 1, "Game IDs must be hashed, not paths.");
        await ExpectAsync<InvalidDataException>(() => cache.SaveAsync(id, ArtworkFace.Cover, [1, 2, 3], ArtworkFit.Fit));
        using (var cancel = new CancellationTokenSource()) { cancel.Cancel(); await ExpectAsync<OperationCanceledException>(() => cache.SaveAsync(id, ArtworkFace.Cover, bytes, ArtworkFit.Fit, cancellationToken: cancel.Token)); }
        Check((await cache.LoadAsync(id)).Cover!.Selection == saved.Cover.Selection, "Failed/cancelled save replaced prior artwork.");
        await cache.SetFitAsync(id, ArtworkFace.Cover, ArtworkFit.Fit);
        Check((await cache.LoadAsync(id)).Cover!.Selection.Fit == ArtworkFit.Fit, "Fit edit not persisted.");
        await Task.WhenAll(cache.SaveAsync(id, ArtworkFace.Cover, CreateImage(600, 900, 2), ArtworkFit.Fit),
            new ArtworkCache(root).SaveAsync(id, ArtworkFace.Spine, spine, ArtworkFit.CenterCrop));
        Check((await cache.LoadAsync(id)) is { Cover: not null, Spine: not null, HasError: false }, "Concurrent face writes lost a selection.");
        Check(Directory.GetFiles(Directory.GetDirectories(root)[0], "*.image").Length == 2, "Replacement leaves unreferenced image blobs.");
        await cache.ResetAsync(id, ArtworkFace.Cover);
        Check((await cache.LoadAsync(id)) is { Cover: null, Spine: not null }, "Reset must affect only one face.");
        var selectionPath = Directory.GetFiles(root, "selection.json", SearchOption.AllDirectories).Single();
        Check(!File.ReadAllText(selectionPath).Contains(TestKey), "Credential stored in JSON.");
        File.WriteAllText(selectionPath, "{broken");
        Check((await cache.LoadAsync(id)).HasError, "Corrupt selection must be reported.");
        await ExpectAsync<JsonException>(() => cache.SaveAsync(id, ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop));
        Check(File.ReadAllText(selectionPath) == "{broken", "Corrupt metadata must be preserved.");
        File.Delete(selectionPath);
        await cache.SaveAsync(id, ArtworkFace.Cover, bytes, ArtworkFit.CenterCrop);
        var facePath = Directory.GetFiles(root, "*.image", SearchOption.AllDirectories).Single();
        var validInspection = await cache.InspectAsync(id);
        Check(validInspection is { HasCover: true, HasSpine: true, SpineMatchesCover: true, SpineIsDerived: true, HasError: false },
            "InspectAsync failed to report valid cached cover and derived spine.");
        File.WriteAllBytes(facePath, [1, 2, 3]);
        var brokenInspection = await cache.InspectAsync(id);
        Check(brokenInspection is { HasCover: false, HasError: true },
            "InspectAsync failed to detect a tampered blob.");
        Check((await cache.LoadAsync(id)) is { Cover: null, HasError: true }, "Broken cache must use fallback.");
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode(CreateImage(5000, 1, 1))));
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode([137, 80, 78, 71, 13, 10, 26, 10, 0])));
    }

    private static void CheckMatching()
    {
        Check(ArtworkMatcher.Match("Portal™: 2", [new(1, "Portal 2")])?.Id == 1, "Normalized exact match failed.");
        Check(ArtworkMatcher.Match("Portal 2", [new(1, "Portal"), new(2, "Portal 3")]) is null, "Sequel identity lost.");
        Check(ArtworkMatcher.Match("A long adventurous game", [new(1, "A long adventurou game")])?.Id == 1, "Confident spelling correction failed.");
        Check(ArtworkMatcher.Match("A long adventurous game", [new(1, "A long adventurou game"), new(2, "A long adventurous gam")]) is null, "Close fuzzy tie must need review.");
        Check(ArtworkMatcher.Match("Portal", [new(1, "Portal"), new(2, "PORTAL")]) is null, "Duplicate exact names must need review.");
        Check(ArtworkMatcher.Match("An adventurous game edition", [new(1, "An adventurous game")]) is null, "Edition distinction lost.");
        var ranked = ArtworkMatcher.Rank([new(3, ImageUrl, 600, 900, "a", 100), new(2, ImageUrl, 600, 900, "a", 100), new(1, ImageUrl, 342, 482, "a", 1000)]).ToArray();
        Check(ranked.Select(c => c.Id).SequenceEqual([2, 3, 1]), "Cover ratio/score/stable ranking failed.");
    }

    private sealed class FixtureKeys : IArtworkKeyStore
    {
        public string? Key { get; private set; }
        public bool FailSave { get; set; }
        public string? Read() => Key;
        public void Save(string key) { if (FailSave) throw new ArtworkRequestException("Owned credential failure."); Key = key; }
        public void Remove() => Key = null;
    }
    private static async Task WaitUntilAsync(Func<bool> ready, string message)
    {
        for (var i = 0; i < 400; i++) { if (ready()) return; await Task.Delay(15); }
        throw new TimeoutException(message);
    }
    private static async Task CheckAutomaticAsync(string root)
    {
        var bytes = CreateImage(600, 900, 4);
        var keys = new FixtureKeys();
        var handler = new FixtureHandler();
        var downloads = 0; var searches = 0; var lookups = 0; var active = 0; var peak = 0;
        handler.Respond = async (request, token) =>
        {
            active++; peak = Math.Max(peak, active);
            try
            {
                await Task.Delay(15, token);
                var path = request.RequestUri!.AbsolutePath;
                if (request.RequestUri.Host == ImageUrl.Host) { downloads++; return Image(bytes); }
                Check(request.Headers.Authorization?.Parameter == keys.Read(), "Shared credential not used.");
                if (path.Contains("games/steam")) { lookups++; return Json("{\"success\":true,\"data\":{\"id\":12,\"name\":\"Provider identity title\"}}"); }
                if (path.Contains("autocomplete"))
                {
                    searches++;
                    var name = Uri.UnescapeDataString(path.Split('/')[^1]);
                    return name == "Ambiguous" ? Json("{\"success\":true,\"data\":[{\"id\":1,\"name\":\"Ambiguous\"},{\"id\":2,\"name\":\"Ambiguous\"}]}")
                        : Json(JsonSerializer.Serialize(new { success = true, data = new[] { new { id = 12, name } } }));
                }
                return Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"score\":100,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\",\"mime\":\"image/png\",\"type\":\"static\",\"author\":{\"name\":\"Owned author\"}}]}");
            }
            finally { active--; }
        };
        using var http = new HttpClient(handler);
        using var connection = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        var cache = new ArtworkCache(Path.Combine(root, "automatic"));
        using (var large = new AutomaticArtworkQueue(cache, connection))
        {
            var notifications = 0;
            large.Changed += (_, _) => notifications++;
            large.SetLibrary(Enumerable.Range(0, 2000).Select(i => new GameEntry("large-" + i, "Large fixture " + i, "Manual", "#000000")).ToArray());
            Check(notifications == 1 && large.Results.Count == 2000, "Large-library queue rebuilt progress for every entry.");
            large.Cancel();
            Check(notifications == 2 && large.Results.All(result => result.State == "Cancelled"), "Batch cancel rebuilt progress for every entry.");
        }
        using var queue = new AutomaticArtworkQueue(cache, connection);
        var changedIds = new List<string>();
        queue.ArtworkChanged += (_, e) => changedIds.Add(e.GameId);
        GameEntry[] games = [new("steam-fixture", "Original discovered title", "Steam", "#000000", Installation: new("steam", "123", "unused", InstallationState.Installed)),
            new("manual-fixture", "Manual title", "Manual", "#000000"), new("ambiguous-fixture", "Ambiguous", "Manual", "#000000"),
            new("inert-demo", "Demo", "Demo", "#000000", IsDemo: true)];
        connection.Changed += (_, _) => queue.SetEnabled(connection.CanRequest);
        queue.SetLibrary(games); queue.SetSuspended(false);
        await connection.SaveAsync(TestKey);
        await WaitUntilAsync(() => !queue.IsRunning && queue.Results.All(r => r.State != "Queued"), "Automatic batch did not complete.");
        Check(downloads == 2 && lookups == 1 && peak <= 2, "Automatic identity/bounded transport failed.");
        Check(changedIds.Order().SequenceEqual(new[] { "manual-fixture", "steam-fixture" }),
            "Automatic artwork notifications lost the changed game identity.");
        Check(queue.Results.Single(r => r.GameId == "ambiguous-fixture").State == "Needs review" && queue.Results.Count == 3, "Ambiguity/demo handling failed.");
        var saved = await cache.LoadAsync("steam-fixture");
        Check(saved is { Cover.Selection.Origin: ArtworkOrigin.Automatic, Spine.Selection.Origin: ArtworkOrigin.Derived }
            && saved.Cover.Selection.GameId == 12 && new GameCasePresentation(games[0], cachedArtwork: saved).ShowSpineTitle, "Automatic origins/derived title missing.");
        queue.Retry(); queue.Retry();
        await WaitUntilAsync(() => !queue.IsRunning, "Cached retry did not finish.");
        Check(downloads == 2, "Cached retry duplicated downloads.");
        using (var reopened = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read)))
        {
            Check(reopened.HasKey && reopened.Status.StartsWith("Saved"), "Saved connection lost on recreation.");
            await reopened.DownloadAsync(ImageUrl);
            Check(reopened.State == ArtworkConnectionState.Saved, "An unauthenticated CDN image falsely validated the saved API key.");
            await reopened.SearchAsync("Original discovered title");
            Check(reopened.State == ArtworkConnectionState.Connected, "Successful authenticated API lookup did not mark the connection as working.");
            var respond = handler.Respond;
            handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            try
            {
                await ExpectAsync<ArtworkRequestException>(() => reopened.DownloadAsync(ImageUrl));
                Check(reopened.State == ArtworkConnectionState.Connected && reopened.CanRequest,
                    "A denied CDN image incorrectly rejected the authenticated API connection.");
            }
            finally { handler.Respond = respond; }
        }
        // A manual cover committed while an automatic download was in flight must win the atomic commit.
        await cache.SaveAsync("race", ArtworkFace.Cover, bytes, ArtworkFit.Fit);
        Check(!await cache.SaveAutomaticAsync("race", CreateImage(600, 900, 5), new(1, ImageUrl, 600, 900, "author"), 12), "Automatic save overwrote manual cover.");
        await cache.SaveAsync("race", ArtworkFace.Spine, CreateImage(100, 860, 6), ArtworkFit.Fit);
        var manualSpine = (await cache.LoadAsync("race")).Spine!.Selection;
        await cache.SaveAsync("race", ArtworkFace.Cover, CreateImage(600, 900, 7), ArtworkFit.CenterCrop);
        Check((await cache.LoadAsync("race")).Spine!.Selection == manualSpine, "Manual spine was replaced.");
        await cache.SaveAsync("derived", ArtworkFace.Cover, bytes, ArtworkFit.Fit);
        await cache.SaveAsync("derived", ArtworkFace.Cover, CreateImage(600, 900, 7), ArtworkFit.CenterCrop);
        var derived = await cache.LoadAsync("derived");
        Check(derived.Cover!.Selection.Blob == derived.Spine!.Selection.Blob, "Derived spine did not track its cover.");
        Check(ReferenceEquals(derived.Cover.Image, derived.Spine.Image) && derived.Cover.Image.IsFrozen,
            "Identical verified cover/spine blobs did not share frozen pixels.");
        var sharedBlob = Path.Combine(root, "automatic", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("derived"))), derived.Cover.Selection.Blob);
        File.WriteAllBytes(sharedBlob, CreateImage(600, 900, 8));
        Check((await cache.LoadAsync("derived")) is { Cover: null, Spine: null, HasError: true },
            "Shared bitmap reuse bypassed cache integrity validation.");
        // Protected newer metadata must remain untouched by both automatic commits and queue retries.
        await cache.SaveAsync("protected", ArtworkFace.Cover, bytes, ArtworkFit.Fit);
        var protectedFile = Path.Combine(root, "automatic", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("protected"))), "selection.json");
        var protectedJson = File.ReadAllText(protectedFile).Replace("\"Version\":1", "\"Version\":9"); File.WriteAllText(protectedFile, protectedJson);
        await ExpectAsync<InvalidDataException>(() => cache.SaveAutomaticAsync("protected", bytes, new(1, ImageUrl, 600, 900, "author"), 12));
        Check(File.ReadAllText(protectedFile) == protectedJson && (await cache.LoadAsync("protected")).HasError, "Newer cache was replaced.");
        connection.Remove();
        Check(!connection.HasKey && (await cache.LoadAsync("steam-fixture")).Cover is not null, "Key removal discarded art.");
        keys.FailSave = true;
        await ExpectAsync<ArtworkRequestException>(() => connection.SaveAsync(TestKey));
        Check(!connection.HasKey && !connection.CanRequest, "Failed credential save claimed connection success.");
        keys.FailSave = false;
        handler.Respond = (_, _) => throw new HttpRequestException("Offline fixture");
        await connection.SaveAsync(TestKey);
        Check(keys.Read() == TestKey && connection.HasKey && !connection.CanRequest, "Offline check discarded saved credential.");
        handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var before = handler.Count;
        await connection.TestAsync();
        Check(!connection.CanRequest && handler.Count == before + 1, "Rejected key not stopped.");
        await ExpectAsync<ArtworkRequestException>(() => connection.SearchAsync("blocked"));
        Check(handler.Count == before + 1, "Rejected connection kept sending requests.");
        // Pause cancels an unfinished request and requeues it. Resume and retry stay bounded.
        handler.Respond = async (request, token) => { await Task.Delay(Timeout.Infinite, token); return Json("{}"); };
        keys.Save(TestKey);
        using var resumed = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        using var pausedQueue = new AutomaticArtworkQueue(cache, resumed);
        pausedQueue.SetLibrary([new("pause", "Paused title", "Manual", "#000000")]); pausedQueue.SetEnabled(true); pausedQueue.SetSuspended(false);
        await WaitUntilAsync(() => active == 0 && pausedQueue.Results.Any(r => r.State == "Fetching"), "Pause fixture did not start.");
        pausedQueue.SetSuspended(true);
        await WaitUntilAsync(() => !pausedQueue.IsRunning, "Fullscreen suspension did not cancel requests.");
        Check(pausedQueue.Results.Single().State == "Queued" && (await cache.LoadAsync("pause")).Cover is null, "Pause lost pending game or saved partial art.");
        handler.Respond = (request, _) => Task.FromResult(request.RequestUri!.Host == ImageUrl.Host ? Image(bytes)
            : request.RequestUri.AbsolutePath.Contains("autocomplete") ? Json("{\"success\":true,\"data\":[{\"id\":12,\"name\":\"Paused title\"}]}")
            : Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\"}]}"));
        pausedQueue.SetSuspended(false);
        await WaitUntilAsync(() => !pausedQueue.IsRunning, "Suspended work did not resume.");
        Check((await cache.LoadAsync("pause")) is { Cover: not null, Spine: not null }, "Resume did not fill both faces.");
        await cache.ResetAsync("preview-pause", ArtworkFace.Cover);
        await cache.ResetAsync("preview-pause", ArtworkFace.Spine);
        handler.Respond = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return Json("{}"); };
        using var previewQueue = new AutomaticArtworkQueue(cache, resumed);
        previewQueue.SetLibrary([new("preview-pause", "Preview paused title", "Manual", "#000000")]);
        previewQueue.SetEnabled(true); previewQueue.SetSuspended(false);
        await WaitUntilAsync(() => active == 0 && previewQueue.Results.Any(r => r.State == "Fetching"), "Preview pause fixture did not start.");
        previewQueue.SetPreviewPaused(true);
        await WaitUntilAsync(() => !previewQueue.IsRunning, "Settings preview did not stop artwork work.");
        Check(previewQueue.Results.Single().State == "Queued"
            && (await cache.LoadAsync("preview-pause")) is { Cover: null, Spine: null },
            "Settings preview pause lost the interrupted missing-artwork job or saved partial art.");
        previewQueue.Retry();
        Check(!previewQueue.IsRunning && previewQueue.Results.Single().State == "Queued",
            "Retry pumped artwork while settings preview was paused.");
        handler.Respond = (request, _) => Task.FromResult(request.RequestUri!.Host == ImageUrl.Host ? Image(bytes)
            : request.RequestUri.AbsolutePath.Contains("autocomplete") ? Json("{\"success\":true,\"data\":[{\"id\":12,\"name\":\"Preview paused title\"}]}")
            : Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\"}]}"));
        previewQueue.SetPreviewPaused(false);
        await WaitUntilAsync(() => !previewQueue.IsRunning, "Leaving settings preview did not resume queued work.");
        Check((await cache.LoadAsync("preview-pause")) is { Cover: not null, Spine: not null },
            "Resumed preview-paused queue did not fill missing artwork.");
        previewQueue.SetPreviewPaused(true);
        previewQueue.Retry();
        previewQueue.Cancel();
        previewQueue.SetPreviewPaused(false);
        Check(previewQueue.Results.Single().State == "Cancelled" && !previewQueue.IsRunning,
            "Leaving settings preview restarted explicitly cancelled artwork work.");
        pausedQueue.SetSuspended(true); pausedQueue.Retry();
        pausedQueue.Cancel(); pausedQueue.SetSuspended(false);
        Check(pausedQueue.Results.Single().State == "Cancelled" && !pausedQueue.IsRunning, "Explicit cancel restarted on resume.");
    }

    private sealed class FixtureStartup : GameShelf.App.Background.ILogonStartup
    {
        public bool IsEnabled => false;
        public void SetEnabled(bool enabled) { }
    }
    private static async Task CheckSettingsConnectionAsync(string root)
    {
        var keys = new FixtureKeys();
        var handler = new FixtureHandler { Respond = (_, _) => Task.FromResult(Json("{\"success\":true,\"data\":[]}")) };
        using var http = new HttpClient(handler);
        using var connection = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        var session = new GameShelf.App.Settings.SettingsSession(new GameShelf.Core.Settings.JsonSettingsStore(Path.Combine(root, "artwork-settings.json")), new FixtureStartup());
        await session.LoadAsync();
        var dialog = new GameShelf.App.Settings.SettingsWindow(session, [], [], () => Task.CompletedTask, connection, artworkPage: true);
        dialog.Show();
        try
        {
            ((PasswordBox)dialog.FindName("ApiKey")).Password = TestKey;
            ((Button)dialog.FindName("SaveKey")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => ((Button)dialog.FindName("TestKey")).IsEnabled, "Settings key save did not finish.");
            Check(connection.CanRequest && ((PasswordBox)dialog.FindName("ApiKey")).Password.Length == 0, "Settings did not persist/test/clear key entry.");
            Check(((TextBlock)dialog.FindName("SavedKeyMask")).IsVisible && !((Button)dialog.FindName("SaveKey")).IsEnabled,
                "Stored key mask is missing or can be submitted as a replacement.");
            Check(((TextBlock)dialog.FindName("ConnectionStatus")).Text == "Connected"
                && ((SolidColorBrush)((TextBlock)dialog.FindName("ConnectionStatus")).Foreground).Color.G > 150,
                "Successful API validation did not show a green Connected badge.");
            Check(!File.Exists(Path.Combine(root, "artwork-settings.json")), "Saving a credential wrote preferences or secret JSON.");
        }
        finally { dialog.Close(); }
        var reopened = new GameShelf.App.Settings.SettingsWindow(session, [], [], () => Task.CompletedTask, connection, artworkPage: true);
        reopened.Show();
        try
        {
            Check(((TextBlock)reopened.FindName("ConnectionStatus")).Text.Contains("Connected")
                && ((TextBlock)reopened.FindName("SavedKeyMask")).IsVisible, "Settings reopen lost the saved mask or shared connection status.");
            handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            ((Button)reopened.FindName("TestKey")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => ((Button)reopened.FindName("TestKey")).IsEnabled, "Failed Settings connection check did not finish.");
            var color = ((SolidColorBrush)((TextBlock)reopened.FindName("ConnectionStatus")).Foreground).Color;
            Check(connection.State == ArtworkConnectionState.Failed && ((TextBlock)reopened.FindName("ConnectionStatus")).Text == "Connection failed"
                && color.R > color.G && ((TextBlock)reopened.FindName("SavedKeyMask")).IsVisible,
                "Rejected saved key lost its mask or failed to show red connection status.");
            ((Button)reopened.FindName("RemoveKey")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(keys.Read() is null && ((TextBlock)reopened.FindName("SavedKeyMask")).Visibility == Visibility.Collapsed,
                "Removing the saved key left its mask visible.");
        }
        finally { reopened.Close(); }

        using var queue = new AutomaticArtworkQueue(new ArtworkCache(Path.Combine(root, "double-click-cache")), connection);
        GameEntry[] games = [new("fixture-one", "Same title", "Fixture", "#000000"), new("fixture-two", "Same title", "Fixture", "#000000")];
        queue.SetLibrary(games);
        string? edited = null;
        var editor = new GameShelf.App.Settings.SettingsWindow(session, games, [], () => Task.CompletedTask,
            connection, queue, id => edited = id, artworkPage: true);
        editor.Show(); editor.UpdateLayout();
        try
        {
            var list = (ListBox)editor.FindName("ArtworkResults");
            list.SelectedIndex = 1;
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = row });
            Check(edited == ((ArtworkJobResult)row.Content).GameId, "Double-click artwork editing lost the clicked game's identity.");
            edited = null;
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = list });
            Check(edited is null, "Double-clicking empty artwork list space opened the previous selection.");
        }
        finally { editor.Close(); }
    }

    private static async Task CheckCredentialsAsync()
    {
        var target = "GameShelf/Tests/" + Guid.NewGuid().ToString("N");
        var keys = new WindowsArtworkKeyStore(target);
        try
        {
            Check(keys.Read() is null, "New credential should be absent.");
            keys.Save(TestKey);
            Check(new WindowsArtworkKeyStore(target).Read() == TestKey, "Windows credential roundtrip failed.");
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "GameShelf.Artwork.SmokeTests.exe")) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--check-credential"); start.ArgumentList.Add(target);
            using var restarted = System.Diagnostics.Process.Start(start)!;
            await restarted.WaitForExitAsync();
            Check(restarted.ExitCode == 0, "A fresh process could not reuse the saved credential.");
            Check(WindowsArtworkKeyStore.TargetForDataDirectory(null) == "GameShelf/SteamGridDB"
                && WindowsArtworkKeyStore.TargetForDataDirectory(Path.GetTempPath()) != "GameShelf/SteamGridDB", "Normal credential target or diagnostic isolation changed.");
            keys.Remove();
            Check(keys.Read() is null, "Credential deletion failed.");
        }
        finally { keys.Remove(); }
    }

    private static async Task CheckPickerAsync(string root)
    {
        var handler = new FixtureHandler { Respond = (request, _) => Task.FromResult(request.RequestUri!.Host == ImageUrl.Host ? Image(CreateImage(600, 900, 1))
            : request.RequestUri.AbsolutePath.Contains("autocomplete") ? Json("{\"success\":true,\"data\":[{\"id\":12,\"name\":\"Owned fixture\"}]}")
            : Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\",\"author\":{\"name\":\"Owned fixture\"}}]}")) };
        using var http = new HttpClient(handler);
        var cache = new ArtworkCache(Path.Combine(root, "picker"));
        var game = new GameEntry("fixture", "OWNED FIXTURE", "TEST", "#365C70", IsDemo: true);
        var keys = new FixtureKeys(); keys.Save(TestKey);
        using var connection = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        var window = new ArtworkWindow([game], cache, connection);
        var changes = 0;
        window.ArtworkChanged += (_, e) => { Check(e.GameId == game.Id, "Editor artwork notification lost game identity."); changes++; };
        window.Show();
        try
        {
            await ReadyAsync(window);
            Check(handler.Count == 0, "Opening picker must not contact network.");
            window.UpdateLayout();
            foreach (var name in new[] { "FitImage", "SaveFit", "UseButton" })
            {
                var control = (FrameworkElement)window.FindName(name);
                var bounds = control.TransformToAncestor(window).TransformBounds(new Rect(control.RenderSize));
                Check(bounds.Top >= 0 && bounds.Bottom <= window.ActualHeight && bounds.Height > 0, name + " clipped in picker.");
            }
            Click(window, "SearchButton"); await ReadyAsync(window);
            var matches = (ListBox)window.FindName("Matches"); matches.SelectedIndex = 0;
            Click(window, "LoadButton"); await ReadyAsync(window);
            ((ListBox)window.FindName("Candidates")).SelectedIndex = 0; await ReadyAsync(window);
            Check(((Image)window.FindName("ArtworkPreview")).Source is not null, "Picker did not display downloaded preview.");
            Check((await cache.LoadAsync(game.Id)).Cover is null, "Preview must not persist without Use.");
            ((CheckBox)window.FindName("FitImage")).IsChecked = true;
            Click(window, "UseButton"); await ReadyAsync(window);
            var saved = await cache.LoadAsync(game.Id);
            Check(saved.Cover is not null && saved.Cover.Selection.Fit == ArtworkFit.Fit && changes == 1, "Picker save failed.");
            var presentation = new GameCasePresentation(game, cachedArtwork: saved);
            Check(presentation.Cover is not null && presentation.CoverStretch == Stretch.Uniform, "Presentation lost cached image/fit.");
            ((ComboBox)window.FindName("FacePicker")).SelectedIndex = 1; await ReadyAsync(window);
            Check(((TextBlock)window.FindName("SpinePreviewTitle")).Visibility == Visibility.Visible
                && window.FindName("ApiKey") is null, "Derived spine preview or credential-free editor failed.");
            Click(window, "SearchButton"); await ReadyAsync(window);
            Check(((ListBox)window.FindName("Matches")).Items.Count == 1, "Spine workflow could not reuse the shared key.");
            ((ComboBox)window.FindName("FacePicker")).SelectedIndex = 0; await ReadyAsync(window);
            Click(window, "RefreshArtwork"); await ReadyAsync(window);
            Check(changes == 2, "Picker refresh failed.");
            Click(window, "ResetButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Cover is null && changes == 3, "Picker reset failed.");
            handler.Respond = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return Json("{}"); };
            Click(window, "SearchButton");
            Check(((Button)window.FindName("CancelWork")).IsEnabled, "Picker cancellation missing.");
            Click(window, "CancelWork"); await ReadyAsync(window);
            Check(((TextBlock)window.FindName("Status")).Text.Contains("Cancelled"), "Picker cancel status missing.");
        }
        finally { window.Close(); }
    }

    private static void Click(ArtworkWindow window, string name) { var button = (Button)window.FindName(name); Check(button.IsEnabled, name + " disabled."); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    private static async Task ReadyAsync(ArtworkWindow window)
    {
        for (var i = 0; i < 200; i++) { await Task.Delay(15); if (!((Button)window.FindName("CancelWork")).IsEnabled) return; }
        throw new TimeoutException("Picker did not become idle.");
    }

    private static byte[] CreateImage(int width, int height, int variant)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var offset = (y * width + x) * 4;
            var border = x < width / 12 || x >= width * 11 / 12 || y < height / 12 || y >= height * 11 / 12;
            pixels[offset] = (byte)(border ? 200 : 65 + variant * 12);
            pixels[offset + 1] = (byte)(border ? 170 : 85 + y * 80 / height);
            pixels[offset + 2] = (byte)(border ? 80 : 35 + x * 60 / width);
            pixels[offset + 3] = 255;
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    private static async Task PrepareCaptureAsync(string directory)
    {
        var cache = new ArtworkCache(directory);
        for (var i = 1; i <= 8; i++)
        {
            await cache.SaveAsync($"demo-{i:00}", ArtworkFace.Cover, CreateImage(600, 900, i), ArtworkFit.CenterCrop);
            if (i != 1) await cache.SaveAsync($"demo-{i:00}", ArtworkFace.Spine, CreateImage(100, 860, i), ArtworkFit.CenterCrop);
        }
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected HTTP request.");
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Count++; return Respond(request, cancellationToken); }
    }
    private sealed class UnseekableStream(byte[] bytes) : MemoryStream(bytes, false)
    { public override bool CanSeek => false; }
}
