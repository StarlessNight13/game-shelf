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

internal static partial class Program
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
                CheckDecodeSizing();
                await CheckSizedCacheAsync(Path.Combine(root, "sized"));
                await CheckHeroCacheAsync(Path.Combine(root, "hero-cache"));
                await CheckLogoCacheAsync(Path.Combine(root, "logo-cache"));
                await CheckBlobVerificationAsync(Path.Combine(root, "verified"));
                await CheckSizedRefreshAsync();
                await CheckCredentialsAsync();
                CheckMatching();
                await CheckAutomaticAsync(root);
                await CheckArtworkPageAsync(root);
                await CheckPickerAsync(root, show: false);
                if (args.Contains("--background", StringComparer.Ordinal))
                    Console.WriteLine("PASS: background artwork HTTP/cache/credentials/matching/automatic jobs, thumbnails, settings page and unshown picker logic/layout. SKIP: connection dialog and on-screen picker checks.");
                else
                {
                    await CheckSettingsConnectionAsync(root);
                    await CheckPickerAsync(root, show: true);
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
        handler.Respond = (request, _) =>
        {
            Check(request.RequestUri!.AbsolutePath.EndsWith("/heroes/game/12", StringComparison.Ordinal) && request.RequestUri.Query.Contains("types=static")
                && request.RequestUri.Query.Contains("nsfw=false"), "Hero endpoint/filter is wrong.");
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/hero/portrait.png\"},{\"id\":2,\"width\":1920,\"height\":620,\"url\":\"https://cdn2.steamgriddb.com/hero/wide.png\"},{\"id\":3,\"width\":1920,\"height\":620,\"url\":\"https://example.org/untrusted.png\"}]}"));
        };
        Check((await client.GetHeroesAsync(12)).Single().Id == 2, "Unsafe/portrait heroes must be omitted.");
        handler.Respond = (request, _) =>
        {
            Check(request.RequestUri!.AbsolutePath.EndsWith("/logos/game/12", StringComparison.Ordinal) && request.RequestUri.Query.Contains("mimes=image/png&types=static")
                && request.RequestUri.Query.Contains("nsfw=false"), "Logo endpoint/filter is wrong.");
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":300,\"height\":400,\"url\":\"https://cdn2.steamgriddb.com/logo/tall.png\"},{\"id\":2,\"width\":1280,\"height\":400,\"url\":\"https://cdn2.steamgriddb.com/logo/wide.png\"},{\"id\":3,\"width\":1280,\"height\":400,\"mime\":\"image/webp\",\"url\":\"https://cdn2.steamgriddb.com/logo/other.webp\"},{\"id\":4,\"width\":1280,\"height\":400,\"url\":\"https://example.org/untrusted.png\"}]}"));
        };
        Check((await client.GetLogosAsync(12)).Select(logo => logo.Id).SequenceEqual([1, 2]), "Logos of any shape must be listed, without unsafe ones.");
        const string cover = "\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\"";
        handler.Respond = (_, _) => Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1," + cover + ",\"thumb\":\"https://cdn2.steamgriddb.com/thumb/fixture.jpg\"},"
            + "{\"id\":2," + cover + ",\"thumb\":\"https://example.org/thumb.jpg\"},{\"id\":3," + cover + "},{\"id\":4," + cover + ",\"thumb\":17},{\"id\":5," + cover + ",\"thumb\":\"not an address\"}]}"));
        var thumbs = await client.GetPortraitsAsync(12);
        Check(thumbs.Count == 5 && thumbs[0].ThumbnailUrl?.AbsolutePath == "/thumb/fixture.jpg", "Valid thumbnail address was not parsed.");
        Check(thumbs.Skip(1).All(c => c.ThumbnailUrl is null && c.ImageUrl == ImageUrl), "Foreign, missing or malformed thumbnails must fall back without dropping the cover.");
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
        var held = Directory.GetFiles(root, "selection.json", SearchOption.AllDirectories).Single();
        var reader = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var write = cache.SetFitAsync(id, ArtworkFace.Cover, ArtworkFit.CenterCrop);
        await Task.Delay(200);
        Check(!write.IsCompleted, "The fixture reader did not hold up the replace.");
        reader.Dispose(); await write;
        Check((await cache.LoadAsync(id)).Cover!.Selection.Fit == ArtworkFit.CenterCrop, "A save was lost to a short-lived reader.");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            await ExpectAsync<UnauthorizedAccessException>(() => cache.SetFitAsync(id, ArtworkFace.Cover, ArtworkFit.Fit));
        Check(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0, "A refused replace left its temporary file.");
        await Task.WhenAll(cache.SaveAsync(id, ArtworkFace.Cover, CreateImage(600, 900, 2), ArtworkFit.Fit),
            new ArtworkCache(root).SaveAsync(id, ArtworkFace.Spine, spine, ArtworkFit.CenterCrop));
        Check((await cache.LoadAsync(id)) is { Cover: not null, Spine: not null, HasError: false }, "Concurrent face writes lost a selection.");
        Check(Directory.GetFiles(Directory.GetDirectories(root)[0], "*.image").Length == 2, "Replacement leaves unreferenced image blobs.");
        await cache.ResetAsync(id, ArtworkFace.Cover);
        Check((await cache.LoadAsync(id)) is { Cover: null, Spine: not null }, "Reset must affect only one face.");
        var selectionPath = Directory.GetFiles(root, "selection.json", SearchOption.AllDirectories).Single();
        Check(!File.ReadAllText(selectionPath).Contains(TestKey), "Credential stored in JSON.");
        // Legacy v1 selection.json without "Crop" loads cleanly with Crop == null.
        Check((await cache.LoadAsync(id)).Spine!.Selection.Crop is null && !File.ReadAllText(selectionPath).Contains("\"Crop\""),
            "Default/legacy crop should be null and omitted from selection.json.");
        // Custom spine crop persistence + atomic SetPresentationAsync + default normalization.
        var customCrop = new ArtworkCrop(0.18, 0.72, 1.85);
        await cache.SaveAsync(id, ArtworkFace.Spine, spine, ArtworkFit.CenterCrop, crop: customCrop);
        var croppedReload = await new ArtworkCache(root).LoadAsync(id);
        Check(croppedReload.Spine!.Selection.Crop == customCrop, "Custom spine crop did not persist offline.");
        var updatedCrop = new ArtworkCrop(0.84, 0.25, 2.2);
        await cache.SetPresentationAsync(id, ArtworkFace.Spine, ArtworkFit.CenterCrop, updatedCrop);
        Check((await cache.LoadAsync(id)).Spine!.Selection.Crop == updatedCrop, "SetPresentationAsync did not persist updated crop.");
        await cache.SetPresentationAsync(id, ArtworkFace.Spine, ArtworkFit.CenterCrop, ArtworkCrop.Default);
        Check((await cache.LoadAsync(id)).Spine!.Selection.Crop is null && !File.ReadAllText(selectionPath).Contains("\"Crop\""),
            "Default crop must normalize to null and omit Crop from selection.json.");
        // Out-of-range crop in selection.json must be rejected read-only.
        var invalidCropJson = File.ReadAllText(selectionPath).Replace("\"Fit\":0", "\"Fit\":0,\"Crop\":{\"OffsetX\":1.5,\"OffsetY\":0.5,\"Zoom\":1.0}");
        File.WriteAllText(selectionPath, invalidCropJson);
        Check((await cache.LoadAsync(id)).HasError, "Out-of-range crop JSON must be reported as corrupt.");
        Check(File.ReadAllText(selectionPath) == invalidCropJson, "Out-of-range crop JSON must be preserved read-only.");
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
        var before = Snapshot(root);
        var thumbnail = await cache.LoadThumbnailAsync(id, 64, 96);
        Check(thumbnail is { IsFrozen: true, PixelWidth: <= 64, PixelHeight: <= 96 } && thumbnail.PixelHeight >= 90,
            "Thumbnail was not a small frozen decode of the cover.");
        Check(await cache.LoadThumbnailAsync("never-saved", 64, 96) is null && Snapshot(root) == before,
            "Thumbnail loading of a missing game wrote to the cache.");
        using (var cancel = new CancellationTokenSource())
        { cancel.Cancel(); await ExpectAsync<OperationCanceledException>(() => cache.LoadThumbnailAsync(id, 64, 96, cancel.Token)); }
        File.WriteAllBytes(facePath, [1, 2, 3]);
        before = Snapshot(root);
        Check(await cache.LoadThumbnailAsync(id, 64, 96) is null && Snapshot(root) == before,
            "A tampered blob produced a thumbnail or was repaired.");
        var brokenInspection = await cache.InspectAsync(id);
        Check(brokenInspection is { HasCover: false, HasError: true },
            "InspectAsync failed to detect a tampered blob.");
        Check((await cache.LoadAsync(id)) is { Cover: null, HasError: true }, "Broken cache must use fallback.");
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode(CreateImage(5000, 1, 1))));
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode([137, 80, 78, 71, 13, 10, 26, 10, 0])));
    }

    private static string Snapshot(string root) => string.Join('|', Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(path => File.Exists(path) ? path + ":" + new FileInfo(path).Length : path));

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
        var derivedCrop = new ArtworkCrop(0.12, 0.5, 1.5);
        var derivedCoverBytes = CreateImage(600, 900, 9);
        await cache.SaveAsync("derived", ArtworkFace.Cover, derivedCoverBytes, ArtworkFit.CenterCrop, derivedSpineCrop: derivedCrop);
        Check((await cache.LoadAsync("derived")).Spine!.Selection.Crop == derivedCrop, "Derived spine crop was not saved with cover.");
        await cache.SaveAsync("derived", ArtworkFace.Cover, derivedCoverBytes, ArtworkFit.Fit);
        Check((await cache.LoadAsync("derived")).Spine!.Selection.Crop == derivedCrop, "Refreshing identical cover blob lost derived spine crop.");
        Check(!await cache.DeriveSpineAsync("derived") && (await cache.LoadAsync("derived")).Spine!.Selection.Crop == derivedCrop,
            "DeriveSpineAsync altered or lost crop for matching derived cover blob.");
        await cache.SaveAsync("derived", ArtworkFace.Cover, CreateImage(600, 900, 10), ArtworkFit.CenterCrop);
        Check((await cache.LoadAsync("derived")).Spine!.Selection.Crop is null, "Replacing cover image must reset derived spine crop.");
        await cache.SaveAsync("derived", ArtworkFace.Cover, CreateImage(600, 900, 7), ArtworkFit.CenterCrop);
        derived = await cache.LoadAsync("derived");
        var sharedBlob = Path.Combine(root, "automatic", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("derived"))), derived.Cover!.Selection.Blob);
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
        await pausedQueue.RefreshAsync("pause");
        Check(pausedQueue.Results.Single().State == "Fetching", "Re-reading disturbed a game being fetched.");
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
    private static object ArtworkControl(GameShelf.App.Settings.SettingsWindow window, string name) =>
        ((FrameworkElement)window.FindName("ArtworkView")).FindName(name);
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
            ((PasswordBox)ArtworkControl(dialog, "ApiKey")).Password = TestKey;
            ((Button)ArtworkControl(dialog, "SaveKey")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => ((MenuItem)ArtworkControl(dialog, "TestKey")).IsEnabled, "Settings key save did not finish.");
            Check(connection.CanRequest && ((PasswordBox)ArtworkControl(dialog, "ApiKey")).Password.Length == 0, "Settings did not persist/test/clear key entry.");
            Check(((TextBlock)ArtworkControl(dialog, "SavedKeyMask")).IsVisible && !((Button)ArtworkControl(dialog, "SaveKey")).IsEnabled,
                "Stored key mask is missing or can be submitted as a replacement.");
            Check(((TextBlock)ArtworkControl(dialog, "ConnectionStatus")).Text == "Connected"
                && ((SolidColorBrush)((TextBlock)ArtworkControl(dialog, "ConnectionStatus")).Foreground).Color.G > 150,
                "Successful API validation did not show a green Connected badge.");
            Check(!File.Exists(Path.Combine(root, "artwork-settings.json")), "Saving a credential wrote preferences or secret JSON.");
        }
        finally { dialog.Close(); }
        var reopened = new GameShelf.App.Settings.SettingsWindow(session, [], [], () => Task.CompletedTask, connection, artworkPage: true);
        reopened.Show();
        try
        {
            Check(((TextBlock)ArtworkControl(reopened, "ConnectionStatus")).Text.Contains("Connected")
                && ((TextBlock)ArtworkControl(reopened, "SavedKeyMask")).IsVisible, "Settings reopen lost the saved mask or shared connection status.");
            handler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            ((MenuItem)ArtworkControl(reopened, "TestKey")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitUntilAsync(() => ((MenuItem)ArtworkControl(reopened, "TestKey")).IsEnabled, "Failed Settings connection check did not finish.");
            var color = ((SolidColorBrush)((TextBlock)ArtworkControl(reopened, "ConnectionStatus")).Foreground).Color;
            Check(connection.State == ArtworkConnectionState.Failed && ((TextBlock)ArtworkControl(reopened, "ConnectionStatus")).Text == "Connection failed"
                && color.R > color.G && ((TextBlock)ArtworkControl(reopened, "SavedKeyMask")).IsVisible,
                "Rejected saved key lost its mask or failed to show red connection status.");
            ((MenuItem)ArtworkControl(reopened, "RemoveKey")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(keys.Read() is null && ((TextBlock)ArtworkControl(reopened, "SavedKeyMask")).Visibility == Visibility.Collapsed,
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
            var list = (ListBox)ArtworkControl(editor, "ArtworkResults");
            list.SelectedIndex = 1;
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = row });
            Check(edited == ((GameShelf.App.Settings.ArtworkRow)row.Content).GameId, "Double-click artwork editing lost the clicked game's identity.");
            edited = null;
            list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Control.MouseDoubleClickEvent, Source = list });
            Check(edited is null, "Double-clicking empty artwork list space opened the previous selection.");
        }
        finally { editor.Close(); }
    }

    private static async Task SettleAsync()
        => await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    private static void Layout(FrameworkElement element, double width = 560, double height = 520)
    {
        element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout();
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    /// <summary>The Settings → Artwork page without any window: no focus, pointer or keyboard input.</summary>
    private static async Task CheckArtworkPageAsync(string root)
    {
        var keys = new FixtureKeys();
        var bytes = CreateImage(600, 900, 3);
        var limited = false;
        var handler = new FixtureHandler();
        handler.Respond = (request, token) =>
        {
            if (limited) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var path = request.RequestUri!.AbsolutePath;
            if (request.RequestUri.Host == ImageUrl.Host) return Task.FromResult(Image(bytes));
            if (path.Contains("autocomplete"))
            {
                var name = Uri.UnescapeDataString(path.Split('/')[^1]);
                if (name == "Retry Fixture") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (name == "Queued Fixture") return WaitForCancellationAsync(token);
                return Task.FromResult(name.StartsWith("Unsure", StringComparison.Ordinal) ? Json("{\"success\":true,\"data\":[]}")
                    : Json(JsonSerializer.Serialize(new { success = true, data = new[] { new { id = 12, name } } })));
            }
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1,\"width\":600,\"height\":900,\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\"}]}"));
        };
        static async Task<HttpResponseMessage> WaitForCancellationAsync(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return Json("{}");
        }
        using var http = new HttpClient(handler);
        using var connection = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        var cache = new ArtworkCache(Path.Combine(root, "page"));
        using var queue = new AutomaticArtworkQueue(cache, connection);
        GameEntry[] games = [new("a", "Alpha Orchard", "Manual", "#000000"), new("b", "Birch Signal", "Manual", "#000000"),
            new("u", "Unsure Voyage", "Manual", "#000000"), new("z1", "Zephyr Twin", "Manual", "#000000"), new("z2", "Zephyr Twin", "Manual", "#000000")];
        queue.SetLibrary(games);
        var session = new GameShelf.App.Settings.SettingsSession(new GameShelf.Core.Settings.JsonSettingsStore(Path.Combine(root, "page-settings.json")), new FixtureStartup());
        await session.LoadAsync();
        string? edited = null;
        var view = new GameShelf.App.Settings.ArtworkSettingsView();
        view.Attach(session, games.Length, connection, queue, id => edited = id);
        view.Populate(session.Current);
        Layout(view);
        T Part<T>(string name) where T : class => (T)view.FindName(name);
        var list = Part<ListBox>("ArtworkResults");
        var pause = Part<TextBlock>("ArtworkPause");
        var summary = Part<TextBlock>("ArtworkSummary");
        string[] Ids() => list.Items.Cast<GameShelf.App.Settings.ArtworkRow>().Select(row => row.GameId).ToArray();
        void Click(string name) => Part<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Regression: the icon button's glyph font must not be inherited by its popup menu text.
        var connectionButton = Part<Button>("ConnectionMenu");
        Check(connectionButton.FontFamily.ToString().Contains("Segoe Fluent Icons", StringComparison.Ordinal)
            && connectionButton.ContextMenu!.FontFamily.ToString().Contains("Segoe UI", StringComparison.Ordinal)
            && !connectionButton.ContextMenu.FontFamily.ToString().Contains("Segoe Fluent Icons", StringComparison.Ordinal),
            "Connection menu inherited the glyph font from its icon button.");

        // Without a key nothing is presented as queued, and the page says what is needed.
        Check(Part<FrameworkElement>("KeyEditor").Visibility == Visibility.Visible && !Part<Button>("RetryArtwork").IsEnabled
            && pause.Text.Contains("Add a SteamGridDB key") && summary.Text == "5 not fetched"
            && list.Items.Cast<GameShelf.App.Settings.ArtworkRow>().All(row => row.StateText == "Not fetched"),
            "Page without a key showed queued work or no explanation.");

        // The key field is cleared, the fixed mask marks the stored key and the editor closes.
        var key = Part<PasswordBox>("ApiKey");
        key.Password = TestKey; Click("SaveKey");
        await WaitUntilAsync(() => ((MenuItem)view.FindName("TestKey")).IsEnabled, "Page key save did not finish.");
        await SettleAsync();
        Check(keys.Read() == TestKey && key.Password.Length == 0 && !Part<Button>("SaveKey").IsEnabled
            && Part<TextBlock>("SavedKeyMask") is { Visibility: Visibility.Visible, Text: "****************" }
            && Part<FrameworkElement>("KeyEditor").Visibility == Visibility.Collapsed
            && Part<Button>("ChangeKey").Visibility == Visibility.Visible, "Saved key was not cleared, masked or collapsed.");
        Click("ChangeKey"); key.Password = "partial";
        Check(Part<FrameworkElement>("KeyEditor").Visibility == Visibility.Visible, "Change key did not open the editor.");
        Click("CancelKey");
        Check(key.Password.Length == 0 && Part<FrameworkElement>("KeyEditor").Visibility == Visibility.Collapsed && keys.Read() == TestKey,
            "Cancel kept typed key text or changed the stored key.");

        // Hidden games are left out of the rows and every count, and return when shown again.
        view.SetHiddenGames(["b", "z1"]);
        Check(Ids().SequenceEqual(new[] { "a", "u", "z2" }) && summary.Text == "3 queued"
            && Part<ComboBox>("ArtworkFilter").Items[0]!.ToString() == "All (3)" && queue.Counts.Total == 5,
            "Hidden games appeared on the artwork page: " + summary.Text);
        view.SetHiddenGames(games.Select(game => game.Id));
        Check(list.Items.Count == 0 && Part<FrameworkElement>("ArtworkEmpty").Visibility == Visibility.Visible
            && summary.Text.Length == 0 && Part<Button>("CancelArtwork").Visibility == Visibility.Collapsed, "An all-hidden library still showed artwork work.");
        view.SetHiddenGames([]);
        Check(Ids().Length == 5 && summary.Text == "5 queued", "Games shown again did not return to the artwork page.");

        // Pause reasons.
        queue.SetEnabled(true); queue.SetSuspended(false); queue.SetPreviewPaused(true); await SettleAsync();
        Check(pause.Text.Contains("after you close it") && summary.Text == "5 queued"
            && Part<Button>("CancelArtwork").Visibility == Visibility.Visible, "Preview pause was not explained.");
        queue.SetSuspended(true); await SettleAsync();
        Check(pause.Text.Contains("suspended"), "Suspension was not explained.");
        Click("CancelArtwork"); await SettleAsync();
        Check(pause.Text.Contains("cancelled") && summary.Text == "5 cancelled"
            && Part<Button>("RetryArtwork") is { Visibility: Visibility.Visible, IsEnabled: true }, "Cancelled state was not explained.");
        Click("RetryArtwork"); await SettleAsync();
        Check(pause.Text.Contains("suspended") && queue.HasQueued, "Fetch missing did not queue the games.");
        ((CheckBox)view.FindName("AutomaticArtwork")).IsChecked = false; await SettleAsync();
        Check(pause.Text.Contains("turns off when you save") && view.ApplyTo(session.Current).AutomaticArtwork == false,
            "Automatic fetching draft was not reflected.");
        view.ResetToDefaults();

        // Updates keep the same list, rows and selection.
        var source = list.ItemsSource;
        list.SelectedItem = list.Items.Cast<GameShelf.App.Settings.ArtworkRow>().Single(row => row.GameId == "z2");
        var chosen = list.SelectedItem;
        queue.SetPreviewPaused(false); queue.SetSuspended(false);
        await WaitUntilAsync(() => !queue.IsRunning && !queue.HasQueued, "Page fixture batch did not finish.");
        await SettleAsync(); Layout(view);
        Check(ReferenceEquals(list.ItemsSource, source) && ReferenceEquals(list.SelectedItem, chosen), "Progress rebuilt the list or lost the selection.");
        Check(Ids().SequenceEqual(new[] { "u", "a", "b", "z1", "z2" }) && summary.Text == "4 ready · 1 needs review" && pause.Visibility == Visibility.Collapsed,
            "Attention-first order or summary is wrong: " + summary.Text);
        var sort = Part<ComboBox>("ArtworkSort");
        sort.SelectedIndex = 1;
        Check(Ids().SequenceEqual(new[] { "a", "b", "u", "z1", "z2" }) && ReferenceEquals(list.SelectedItem, chosen), "Title sort failed.");
        sort.SelectedIndex = 2;
        Check(Ids()[^1] == "u", "State sort failed.");
        sort.SelectedIndex = 0;
        var filter = Part<ComboBox>("ArtworkFilter");
        Check(filter.Items.Count == 9 && filter.Items.Cast<object>().Select(item => item.ToString()!).SequenceEqual(new[]
            { "All (5)", "Needs review (1)", "Failed (0)", "Missing (0)", "Queued (0)", "Fetching (0)", "Completed (4)", "Cached (0)", "Cancelled (0)" }),
            "State filter does not cover every state with counts.");
        filter.SelectedIndex = 1;
        Check(Ids().SequenceEqual(new[] { "u" }), "State filter failed.");
        filter.SelectedIndex = 0;
        Part<TextBox>("ArtworkSearch").Text = "  zephyr ";
        Check(Ids().SequenceEqual(new[] { "z1", "z2" }), "Title search failed.");
        Part<TextBox>("ArtworkSearch").Text = "nothing like this";
        Check(list.Items.Count == 0 && Part<FrameworkElement>("ArtworkEmpty").Visibility == Visibility.Visible, "Empty search has no message.");
        Click("ClearFilters");
        Check(list.Items.Count == 5 && Part<FrameworkElement>("ArtworkEmpty").Visibility == Visibility.Collapsed, "Clearing search and filter failed.");

        // Enter and double-click open exactly that game; empty space opens nothing.
        list.SelectedItem = list.Items[4];
        Layout(view);
        view.EditSelected();
        Check(edited == "z2", "Enter lost the selected game's identity.");
        var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(3);
        edited = null;
        list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Control.MouseDoubleClickEvent, Source = container });
        Check(edited == "z1", "Double-click lost the clicked game's identity.");
        edited = null;
        list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Control.MouseDoubleClickEvent, Source = list });
        Check(edited is null, "Double-clicking empty list space opened a game.");

        // Visible rows show their saved cover.
        await WaitUntilAsync(() => Descendants<GameShelf.App.Settings.ArtworkThumbnail>(list).Count(t => t.Source is not null) >= 1,
            "Row thumbnails did not load.");

        // A manual save or reset updates that row from the cache, without requests, downloads or queue work.
        GameShelf.App.Settings.ArtworkRow Row(string id) => list.Items.Cast<GameShelf.App.Settings.ArtworkRow>().Single(row => row.GameId == id);
        var echoes = 0;
        EventHandler<ArtworkChangedEventArgs> echo = (_, _) => echoes++;
        queue.ArtworkChanged += echo;
        var sent = handler.Count;
        queue.SetPreviewPaused(true);
        await cache.SaveAsync("u", ArtworkFace.Cover, bytes, ArtworkFit.Fit);
        await queue.RefreshAsync("u"); await SettleAsync();
        Check(Row("u").State == "Cached" && summary.Text == "5 ready", "A saved cover left its row needing review: " + summary.Text);
        await cache.ResetAsync("u", ArtworkFace.Cover); await cache.ResetAsync("u", ArtworkFace.Spine);
        await queue.RefreshAsync("u"); await SettleAsync();
        Check(Row("u").State == "Missing" && summary.Text == "4 ready · 1 missing" && Ids()[0] == "u" && !queue.HasQueued,
            "A reset game did not read as missing, or was queued: " + summary.Text);
        queue.SetPreviewPaused(false);
        Check(!queue.IsRunning && handler.Count == sent && echoes == 0, "Re-reading a game started work, requests or a change event.");
        queue.ArtworkChanged -= echo;

        // While paused, a queued game that the user fills leaves the queue; failed ones can still be queued again.
        queue.SetPreviewPaused(true);
        queue.SetLibrary([.. games, new("late", "Late Entry", "Manual", "#000000")]);
        await queue.RefreshAsync("late");
        Check(queue.Results.Single(r => r.GameId == "late").State == "Queued", "A queued game without a cover lost its place.");
        queue.Cancel(); await SettleAsync();
        queue.SetLibrary([.. games, new("late", "Late Entry", "Manual", "#000000")]);
        queue.Retry();
        queue.SetLibrary([.. games, new("late", "Late Entry", "Manual", "#000000"), new("later", "Later Entry", "Manual", "#000000")]);
        await cache.SaveAsync("late", ArtworkFace.Cover, bytes, ArtworkFit.Fit);
        await queue.RefreshAsync("late");
        queue.Cancel(); await SettleAsync();
        Check(Row("late").State == "Cached" && Row("later").State == "Cancelled", "A filled game stayed in the queue and was cancelled.");
        queue.Retry();
        await queue.RefreshAsync("a");
        queue.SetLibrary([.. games, new("late", "Late Entry", "Manual", "#000000"), new("later", "Later Entry", "Manual", "#000000")]);
        queue.SetPreviewPaused(false);
        await WaitUntilAsync(() => !queue.IsRunning && !queue.HasQueued, "Refreshed fixture batch did not finish.");
        queue.SetLibrary(games); await SettleAsync();

        // A recoverable failure can be retried while a different game is queued.
        GameEntry retry = new("retry", "Retry Fixture", "Manual", "#000000");
        void PauseAfterFailure(object? sender, EventArgs e)
        {
            if (queue.Counts.Failed > 0) queue.SetPreviewPaused(true);
        }
        queue.Changed += PauseAfterFailure;
        queue.SetLibrary([.. games, retry, new("newer", "Queued Fixture", "Manual", "#000000")]);
        await WaitUntilAsync(() => queue.IsPreviewPaused && !queue.IsRunning, "Recoverable failure did not pause the fixture queue.");
        queue.Changed -= PauseAfterFailure;
        await SettleAsync();
        Check(queue.HasQueued && Part<Button>("RetryArtwork") is { Visibility: Visibility.Visible, IsEnabled: true }
            && Part<Button>("CancelArtwork").Visibility == Visibility.Visible, "Failed games could not be queued again while paused.");
        Click("RetryArtwork");
        Check(queue.Results.Single(result => result.GameId == "retry").State == "Queued" && !queue.IsRunning,
            "Retry did not queue the failed game without resuming paused work.");
        queue.SetLibrary(games);
        queue.SetPreviewPaused(false);
        await WaitUntilAsync(() => !queue.IsRunning, "Retry fixture did not settle.");

        // A rate limit stops the queue and says so.
        limited = true;
        queue.SetLibrary([.. games, new("new", "New Arrival", "Manual", "#000000")]);
        await WaitUntilAsync(() => !queue.IsRunning && queue.StopReason == ArtworkQueueStop.RateLimited, "Rate limit did not stop the queue.");
        await SettleAsync();
        Check(pause.Text.Contains("rate limit") && summary.Text.Contains("failed"), "Rate limit was not explained.");
        Check(!queue.HasQueued && Part<Button>("RetryArtwork") is { Visibility: Visibility.Visible, IsEnabled: true },
            "Rate-limited work did not stop with an available retry action.");
        queue.SetLibrary([.. games, new("new", "New Arrival", "Manual", "#000000"), new("newer", "Newer Arrival", "Manual", "#000000")]);
        await SettleAsync();
        Check(Ids().Contains("newer") && Row("newer").CanEdit && !queue.HasQueued && !queue.IsRunning,
            "A game discovered while fetching was stopped could not be edited, or restarted the queue.");
        limited = false;

        ((MenuItem)view.FindName("RemoveKey")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(keys.Read() is null && Part<TextBlock>("SavedKeyMask").Visibility == Visibility.Collapsed
            && Part<FrameworkElement>("KeyEditor").Visibility == Visibility.Visible, "Removing the key left its mask or closed editor.");
        key.Password = "typed";
        view.Detach();
        Check(key.Password.Length == 0, "Closing the page kept typed key text.");

        // A thousand games stay virtualized.
        using var large = new AutomaticArtworkQueue(cache, connection);
        large.SetLibrary(Enumerable.Range(0, 1000).Select(i => new GameEntry("many-" + i, "Many " + i, "Manual", "#000000")).ToArray());
        var largeView = new GameShelf.App.Settings.ArtworkSettingsView();
        largeView.Attach(session, 1000, connection, large, _ => { });
        largeView.Populate(session.Current);
        Layout(largeView);
        var largeList = (ListBox)largeView.FindName("ArtworkResults");
        Check(largeList.Items.Count == 1000 && Descendants<ListBoxItem>(largeList).Count() is > 0 and < 30, "Large list is not virtualized.");
        largeView.Detach();

        // The dialog passes the draft's visibility on: saved choices when it opens, then unsaved changes.
        queue.SetLibrary(games);
        var hiddenSession = new GameShelf.App.Settings.SettingsSession(new GameShelf.Core.Settings.JsonSettingsStore(Path.Combine(root, "page-hidden.json")), new FixtureStartup());
        await hiddenSession.LoadAsync();
        await hiddenSession.SaveAsync(hiddenSession.Current with { HiddenGames = ["b"] }, updateStartup: false);
        var dialog = new GameShelf.App.Settings.SettingsWindow(hiddenSession, games, [], () => Task.CompletedTask, connection, queue, artworkPage: true);
        string[] Listed() => ((ListBox)ArtworkControl(dialog, "ArtworkResults")).Items.Cast<GameShelf.App.Settings.ArtworkRow>().Select(row => row.GameId).Order().ToArray();
        Check(Listed().SequenceEqual(new[] { "a", "u", "z1", "z2" }), "A saved hidden game is listed under Artwork: " + string.Join(",", Listed()));
        var libraryRows = ((GameShelf.App.Settings.LibrarySettingsView)dialog.FindName("LibraryView")).Rows;
        libraryRows.Single(row => row.Id == "a").Visible = false;
        libraryRows.Single(row => row.Id == "b").Visible = true;
        await SettleAsync();
        Check(Listed().SequenceEqual(new[] { "b", "u", "z1", "z2" }), "Artwork did not follow an unsaved visibility change: " + string.Join(",", Listed()));
        var dialogClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => dialogClosed.TrySetResult();
        dialog.Close();
        await dialogClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Thumbnail memory is bounded, and a late result never lands on a recycled row.
        var pending = new Dictionary<string, TaskCompletionSource<BitmapSource?>>();
        var thumbnails = new GameShelf.App.Settings.ArtworkThumbnails((id, _) => (pending[id] = new()).Task, 2);
        foreach (var id in new[] { "one", "two", "three" })
        { var load = thumbnails.GetAsync(id, default); pending[id].SetResult(null); await load; }
        Check(thumbnails.Count == 2 && !thumbnails.Contains("one"), "Thumbnail memory is not bounded.");
        var stale = thumbnails.GetAsync("four", default); thumbnails.Remove("four"); pending["four"].SetResult(null); await stale;
        Check(!thumbnails.Contains("four"), "A load that predates a change was remembered.");
        var failing = new GameShelf.App.Settings.ArtworkThumbnails((_, _) => Task.FromException<BitmapSource?>(new IOException("fixture")));
        Check(await failing.GetAsync("x", default) is null, "A failed thumbnail load was not contained.");
        var control = new GameShelf.App.Settings.ArtworkThumbnail();
        var first = new GameShelf.App.Settings.ArtworkRow("first", thumbnails);
        var second = new GameShelf.App.Settings.ArtworkRow("second", thumbnails);
        control.DataContext = first; control.DataContext = second;
        var picture = ArtworkImage.Decode(bytes, 64, 96);
        pending["first"].TrySetResult(picture);
        await SettleAsync();
        Check(control.Source is null, "A recycled row received the previous game's thumbnail.");
        pending["second"].SetResult(picture);
        await SettleAsync();
        Check(ReferenceEquals(control.Source, picture), "Thumbnail did not reach its row.");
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

    // show: false runs every picker check on an unshown window (safe in the background); true also shows it.
    private static async Task CheckPickerAsync(string root, bool show)
    {
        var requests = new List<string>();
        TaskCompletionSource? gate = null, late; // gate holds back the next full download of cover 1.
        var full = CreateImage(600, 900, 1);
        var wide = CreateImage(1920, 620, 1);
        const string cover = "\"width\":600,\"height\":900,\"author\":{\"name\":\"Owned fixture\"}";
        Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            if (request.RequestUri.Host == ImageUrl.Host)
                return path == "/hero/wide.png" ? Task.FromResult(Image(wide)) : path == "/grid/fixture.png" && gate is { } held ? Held(held, token) : Task.FromResult(Image(full));
            if (path.Contains("/logos/"))
                return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":8,\"width\":1920,\"height\":620,\"author\":{\"name\":\"Owned fixture\"},\"url\":\"https://cdn2.steamgriddb.com/hero/wide.png\"}]}"));
            if (path.Contains("/heroes/"))
                return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":7,\"width\":1920,\"height\":620,\"author\":{\"name\":\"Owned fixture\"},\"url\":\"https://cdn2.steamgriddb.com/hero/wide.png\"}]}"));
            if (path.Contains("autocomplete"))
                return Task.FromResult(Json(path.Contains("AMBIGUOUS")
                    ? "{\"success\":true,\"data\":[{\"id\":21,\"name\":\"Ambiguous fixture\"},{\"id\":22,\"name\":\"Ambiguous fixture\"}]}"
                    : "{\"success\":true,\"data\":[{\"id\":12,\"name\":\"Owned fixture\"}]}"));
            return Task.FromResult(Json("{\"success\":true,\"data\":[{\"id\":1," + cover + ",\"url\":\"https://cdn2.steamgriddb.com/grid/fixture.png\",\"thumb\":\"https://cdn2.steamgriddb.com/thumb/one.png\"},"
                + "{\"id\":2," + cover + ",\"url\":\"https://cdn2.steamgriddb.com/grid/second.png\"}]}"));
        }
        async Task<HttpResponseMessage> Held(TaskCompletionSource held, CancellationToken token) { await held.Task.WaitAsync(token); return Image(full); }

        var handler = new FixtureHandler { Respond = Respond };
        using var http = new HttpClient(handler);
        var cache = new ArtworkCache(Path.Combine(root, show ? "picker-shown" : "picker"));
        var game = new GameEntry("fixture", "OWNED FIXTURE", "TEST", "#365C70", IsDemo: true);
        var other = new GameEntry("other", "AMBIGUOUS FIXTURE", "TEST", "#705C36", IsDemo: true);
        var keys = new FixtureKeys(); keys.Save(TestKey);
        using var connection = new ArtworkConnection(keys, new SteamGridDbClient(http, keys.Read));
        var window = new ArtworkWindow([game, other], cache, connection);
        Check(GameShelf.App.Controls.WindowTitleBarChrome.IsAttached(window),
            "ArtworkWindow must attach title bar chrome.");
        var changes = 0;
        window.ArtworkChanged += (_, e) => { Check(e.GameId == game.Id, "Editor artwork notification lost game identity."); changes++; };
        T Named<T>(string name) where T : class => (T)window.FindName(name);
        var save = Named<Button>("SaveButton");
        var preview = Named<Image>("ArtworkPreview");
        var covers = Named<ListBox>("Covers");
        var matches = Named<ComboBox>("Matches");
        // Regression: the icon button's glyph font must not be inherited by its popup menu text.
        var moreButton = Named<Button>("MoreButton");
        Check(moreButton.FontFamily.ToString().Contains("Segoe Fluent Icons", StringComparison.Ordinal)
            && Named<ContextMenu>("MoreMenu").FontFamily.ToString().Contains("Segoe UI", StringComparison.Ordinal)
            && !Named<ContextMenu>("MoreMenu").FontFamily.ToString().Contains("Segoe Fluent Icons", StringComparison.Ordinal),
            "Artwork more-actions menu inherited the glyph font from its icon button.");
        void Layout(double width, double height)
        {
            if (show) { window.Width = width; window.Height = height; window.UpdateLayout(); return; }
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(width - 16, height - 39)); // Approximate client area inside the window frame.
            content.Arrange(new Rect(0, 0, width - 16, height - 39));
            content.UpdateLayout();
        }
        void CheckUnclipped(double width, double height)
        {
            Layout(width, height);
            var content = (FrameworkElement)window.Content;
            var area = new Rect(-1, -1, content.ActualWidth + 2, content.ActualHeight + 2);
            foreach (var name in new[] { "GamePicker", "SpineTab", "HeroTab", "LogoTab", "SearchButton", "FillChoice", "FitChoice", "SaveButton", "ImportButton", "MoreButton", "CloseButton", "Status" })
            {
                var control = Named<FrameworkElement>(name);
                var bounds = control.TransformToAncestor(content).TransformBounds(new Rect(control.RenderSize));
                Check(area.Contains(bounds) && (name == "Status" || bounds.Height > 0), name + " clipped in picker at " + width + "x" + height + ".");
            }
        }

        if (show) window.Show();
        try
        {
            await ReadyAsync(window);
            Check(handler.Count == 0, "Opening picker must not contact network.");
            Check(!save.IsEnabled, "Save must be disabled with nothing pending.");
            CheckUnclipped(760, 560); CheckUnclipped(980, 700);

            // A confident match is chosen and its covers load without another step.
            Click(window, "SearchButton"); await ReadyAsync(window);
            Check(matches.SelectedItem is ArtworkGame { Id: 12 } && covers.Items.Count == 2, "Confident match did not load covers automatically.");
            Layout(980, 700);
            await WaitUntilAsync(() => requests.Contains("/thumb/one.png") && requests.Contains("/grid/second.png"), "Visible thumbnails were not requested.");
            Check(!requests.Contains("/grid/fixture.png"), "Browsing must use the thumbnail, not the full image.");

            // A second result set of the same size changes no scroll extent; its thumbnails must still load.
            int Thumbnails() => requests.Count(path => path == "/thumb/one.png");
            var loaded = Thumbnails();
            Click(window, "SearchButton"); await ReadyAsync(window);
            Layout(980, 700);
            await WaitUntilAsync(() => Thumbnails() > loaded, "A second search of the same size left its covers blank.");

            covers.SelectedIndex = 0; await ReadyAsync(window);
            Check(preview.Source is not null, "Picker did not display downloaded preview.");
            Check((await cache.LoadAsync(game.Id)).Cover is null, "Preview must not persist without Save.");
            Check(save.IsEnabled && (string)save.Content == "Save cover" && Named<TextBlock>("BadgeText").Text == "Unsaved preview", "Unsaved cover state is unclear.");
            Named<RadioButton>("FitChoice").IsChecked = true;
            Check((string)save.Content == "Save cover", "Fit on an unsaved cover must stay one save.");
            Click(window, "SaveButton"); await ReadyAsync(window);
            var saved = await cache.LoadAsync(game.Id);
            Check(saved.Cover is not null && saved.Cover.Selection.Fit == ArtworkFit.Fit && saved.Cover.Selection.GameId == 12 && changes == 1, "Picker save failed.");
            Check(!save.IsEnabled && Named<TextBlock>("BadgeText").Text == "On the shelf now", "Save stayed pending after saving.");
            var presentation = new GameCasePresentation(game, cachedArtwork: saved);
            Check(presentation.Cover is not null && presentation.CoverStretch == Stretch.Uniform, "Presentation lost cached image/fit.");

            // Only the fit changed: the same button applies it.
            Named<RadioButton>("FillChoice").IsChecked = true;
            Check(save.IsEnabled && (string)save.Content == "Apply fit", "Changed fit did not offer Apply fit.");
            Named<RadioButton>("FitChoice").IsChecked = true;
            Check(!save.IsEnabled, "Restored fit must leave nothing pending.");

            // A fit chosen for one cover must not become a change to the saved cover while, or after, another fails to load.
            var shown = Named<RadioButton>("FitChoice");
            foreach (var fail in new[] { false, true })
            {
                covers.SelectedIndex = 1; await ReadyAsync(window);
                Named<RadioButton>("FillChoice").IsChecked = true; // The saved cover is Fit.
                gate = new(); late = gate;
                covers.SelectedIndex = 0;
                Check(!save.IsEnabled && (string)save.Content != "Apply fit" && preview.Stretch == Stretch.Uniform,
                    "A fit chosen for another cover was offered for the saved one during a download.");
                if (fail) late.SetException(new HttpRequestException("Owned failure."));
                else Click(window, "CancelWork");
                await ReadyAsync(window); gate = null;
                Check(!save.IsEnabled && shown.IsChecked == true && preview.Stretch == Stretch.Uniform && covers.SelectedIndex < 0
                    && Named<TextBlock>("BadgeText").Text == "On the shelf now", "A failed or cancelled download left the saved fit changed.");
            }
            Named<RadioButton>("FillChoice").IsChecked = true;
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Cover!.Selection.Fit == ArtworkFit.CenterCrop && changes == 2 && !save.IsEnabled, "Apply fit failed.");
            Named<RadioButton>("FitChoice").IsChecked = true;
            Click(window, "SaveButton"); await ReadyAsync(window);

            Named<RadioButton>("SpineTab").IsChecked = true; await ReadyAsync(window);
            Check(Named<TextBlock>("SpinePreviewTitle").Visibility == Visibility.Visible
                && window.FindName("ApiKey") is null, "Derived spine preview or credential-free editor failed.");
            // Interactive spine crop stage, backdrop alignment, zoom, discard, save and reset.
            Check(Named<FrameworkElement>("SpineCropBar").Visibility == Visibility.Visible
                && Named<FrameworkElement>("SpineBackdropHost").Visibility == Visibility.Visible
                && Named<FrameworkElement>("SpineCropSurface").Visibility == Visibility.Visible
                && Named<FrameworkElement>("SpineCropFrame").Visibility == Visibility.Visible,
                "Spine crop controls and overlays must be visible on Spine tab with a Fill image.");
            foreach (var (w, h) in new[] { (760.0, 560.0), (980.0, 700.0) })
            {
                Layout(w, h);
                var content = (FrameworkElement)window.Content;
                var area = new Rect(-1, -1, content.ActualWidth + 2, content.ActualHeight + 2);
                foreach (var name in new[] { "SpineCropBar", "SpineZoomSlider", "ResetCropButton", "SaveButton", "ImportButton", "CloseButton" })
                {
                    var control = Named<FrameworkElement>(name);
                    var bounds = control.TransformToAncestor(content).TransformBounds(new Rect(control.RenderSize));
                    Check(area.Contains(bounds) && bounds.Height > 0, name + " clipped on Spine tab at " + w + "x" + h + ".");
                }
            }
            var spineSurface = Named<System.Windows.Shapes.Rectangle>("SpineCropSurface");
            var spineBackdrop = Named<Image>("SpineBackdropImage");
            var zoomSlider = Named<Slider>("SpineZoomSlider");
            var resetCrop = Named<Button>("ResetCropButton");
            var discard = Named<Button>("DiscardButton");
            Check(!resetCrop.IsEnabled && discard.Visibility == Visibility.Collapsed, "Default spine crop should disable Reset and hide Discard.");
            Check(window.ApplySpinePan(80, 0), "Panning spine preview did not update crop.");
            var expectedLayout = ArtworkCropRenderer.ComputeSpineLayout((BitmapSource)preview.Source!, window.CurrentCrop);
            var surfaceBrush = (ImageBrush)spineSurface.Fill;
            Check(Named<TextBlock>("BadgeText").Text == "Unsaved crop"
                && (string)save.Content == "Apply crop"
                && discard.Visibility == Visibility.Visible
                && resetCrop.IsEnabled
                && save.IsEnabled, "Unsaved spine crop state did not enable Apply crop/Discard/Reset.");
            Check(Math.Abs(surfaceBrush.Viewbox.X - expectedLayout.ViewboxX) < 1e-4
                && Math.Abs(surfaceBrush.Viewbox.Width - expectedLayout.ViewboxWidth) < 1e-4
                && Math.Abs(Canvas.GetLeft(spineBackdrop) - (123.0 + expectedLayout.ImageLeft)) < 1e-3
                && Math.Abs(Canvas.GetTop(spineBackdrop) - (1.0 + expectedLayout.ImageTop)) < 1e-3,
                "Spine crop brush viewbox or backdrop coordinates did not match ArtworkCropRenderer.");
            Click(window, "DiscardButton"); await ReadyAsync(window);
            Check(window.CurrentCrop.IsDefault && !save.IsEnabled && discard.Visibility == Visibility.Collapsed,
                "Discard did not restore saved spine crop.");
            zoomSlider.Value = 1.75;
            Check(window.ApplySpinePan(-55, -25), "Panning zoomed spine preview failed.");
            var chosenCrop = window.CurrentCrop;
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Spine!.Selection.Crop!.RoughlyEquals(chosenCrop) && !save.IsEnabled && changes == 4,
                "Saving spine crop did not persist crop or notify ArtworkChanged.");
            // Fit disables crop overlays and restores ArtworkPreview Uniform; Fill restores crop stage.
            Named<RadioButton>("FitChoice").IsChecked = true;
            Check(Named<FrameworkElement>("SpineBackdropHost").Visibility == Visibility.Collapsed
                && Named<FrameworkElement>("SpineCropSurface").Visibility == Visibility.Collapsed
                && preview.Visibility == Visibility.Visible && preview.Stretch == Stretch.Uniform
                && !zoomSlider.IsEnabled, "Fit mode did not disable spine crop stage.");
            Named<RadioButton>("FillChoice").IsChecked = true;
            Check(Named<FrameworkElement>("SpineBackdropHost").Visibility == Visibility.Visible
                && Named<FrameworkElement>("SpineCropSurface").Visibility == Visibility.Visible
                && zoomSlider.IsEnabled, "Returning to Fill mode did not restore spine crop stage.");
            // Reset crop persists null.
            Click(window, "ResetCropButton");
            Check(window.CurrentCrop.IsDefault && save.IsEnabled && (string)save.Content == "Apply crop",
                "Reset spine crop did not mark default crop pending.");
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Spine!.Selection.Crop is null && changes == 5,
                "Saving reset spine crop did not persist null.");
            // Save non-default crop to test failed/cancelled download restoration, then save picked cover with derived spine crop.
            Check(window.ApplySpinePan(60, 0), "Preparing saved spine crop failed.");
            var savedBeforePick = window.CurrentCrop;
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Spine!.Selection.Crop!.RoughlyEquals(savedBeforePick) && changes == 6,
                "Saving spine crop before download test did not notify ArtworkChanged.");
            Click(window, "SearchButton"); await ReadyAsync(window);
            Check(matches.Items.Count == 1 && covers.Items.Count == 2, "Spine workflow could not reuse the shared key.");
            covers.SelectedIndex = 1; await ReadyAsync(window);
            Check((string)save.Content == "Save cover and derived spine" && !Named<RadioButton>("FitChoice").IsEnabled, "Spine view must say that a cover derives the spine.");
            // Cancelled download restores saved spine crop.
            gate = new(); late = gate;
            covers.SelectedIndex = 0;
            Click(window, "CancelWork"); await ReadyAsync(window); gate = null;
            Check(window.CurrentCrop.RoughlyEquals(savedBeforePick), "Cancelled download lost saved spine crop.");
            // Picked cover on Spine tab carries its own crop into the derived spine.
            covers.SelectedIndex = 1; await ReadyAsync(window);
            Check(window.ApplySpineZoom(1.5) && window.ApplySpinePan(90, -20), "Cropping unsaved derived spine pick failed.");
            var pickedDerivedCrop = window.CurrentCrop;
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Spine!.Selection.Crop!.RoughlyEquals(pickedDerivedCrop) && changes == 7,
                "Saving picked cover from Spine tab did not persist derived spine crop.");
            var beforeCoverActions = changes;
            Named<RadioButton>("CoverTab").IsChecked = true; await ReadyAsync(window);
            Check(!save.IsEnabled && covers.SelectedIndex < 0, "Switching face must drop the unsaved pick.");

            var before = (await cache.LoadAsync(game.Id)).Cover!.Selection;
            Click(window, "RefreshArtwork"); await ReadyAsync(window);
            var refreshed = (await cache.LoadAsync(game.Id)).Cover!.Selection;
            Check(changes == beforeCoverActions + 1 && (refreshed.Fit, refreshed.GridId, refreshed.Author, refreshed.GameId) == (before.Fit, before.GridId, before.Author, before.GameId), "Picker refresh failed.");
            Click(window, "ResetButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)) is { Cover: null } && changes == beforeCoverActions + 2, "Picker reset failed.");

            // The Hero tab lists the same match's heroes and saves without touching the cover.
            var beforeHero = await cache.LoadAsync(game.Id);
            var changesBeforeHero = changes;
            Named<RadioButton>("HeroTab").IsChecked = true; await ReadyAsync(window);
            Check(covers.Items.Count == 1 && requests.Any(path => path.EndsWith("/heroes/game/12", StringComparison.Ordinal))
                && Named<TextBlock>("MatchCaption").Text == "Heroes for", "The Hero tab did not list heroes for the chosen match.");
            CheckUnclipped(760, 560); CheckUnclipped(980, 700);
            covers.SelectedIndex = 0; await ReadyAsync(window);
            Check(save.IsEnabled && (string)save.Content == "Save hero" && !Named<RadioButton>("FitChoice").IsEnabled
                && Math.Abs(Named<FrameworkElement>("PreviewFace").Height - 294 * 620.0 / 1920) < .5, "Hero preview state is wrong.");
            Click(window, "SaveButton"); await ReadyAsync(window);
            var withHero = await cache.LoadAsync(game.Id);
            Check(withHero.Hero is { Selection: { GridId: 7, GameId: 12 } } && withHero.Cover?.Selection == beforeHero.Cover?.Selection
                && withHero.Spine?.Selection == beforeHero.Spine?.Selection && changes == changesBeforeHero + 1, "Saving a hero failed or changed the cover.");
            Check(Named<TextBlock>("BadgeText").Text == "Used in the Dock" && !save.IsEnabled, "Saved hero state is unclear.");
            Click(window, "RefreshArtwork"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)) is { Hero.Selection.GridId: 7 } heroRefreshed && heroRefreshed.Cover?.Selection == beforeHero.Cover?.Selection,
                "Refreshing a hero wrote another face.");
            Click(window, "ResetButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Hero is null, "Hero reset failed.");

            // The Logo tab does the same for logos.
            Named<RadioButton>("LogoTab").IsChecked = true; await ReadyAsync(window);
            Check(covers.Items.Count == 1 && requests.Any(path => path.EndsWith("/logos/game/12", StringComparison.Ordinal))
                && Named<TextBlock>("MatchCaption").Text == "Logos for", "The Logo tab did not list logos for the chosen match.");
            CheckUnclipped(760, 560); CheckUnclipped(980, 700);
            covers.SelectedIndex = 0; await ReadyAsync(window);
            Check(save.IsEnabled && (string)save.Content == "Save logo" && !Named<RadioButton>("FillChoice").IsEnabled
                && preview.Stretch == Stretch.Uniform, "Logo preview state is wrong.");
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)) is { Hero: null, Logo.Selection: { GridId: 8, GameId: 12, Fit: ArtworkFit.Fit } } withLogo
                && withLogo.Cover?.Selection == beforeHero.Cover?.Selection && !save.IsEnabled
                && Named<TextBlock>("BadgeText").Text == "Used in the Dock", "Saving a logo failed or changed another face.");
            Click(window, "RefreshArtwork"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)) is { Hero: null, Logo.Selection.GridId: 8 }, "Refreshing a logo wrote another face.");
            Click(window, "ResetButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Logo is null, "Logo reset failed.");
            window.SetTitleFont(null, 150);
            Named<RadioButton>("CoverTab").IsChecked = true; await ReadyAsync(window);
            Check(Named<TextBlock>("PlaceholderTitle").FontSize == 45, "The editor preview lost the chosen title size.");
            window.SetTitleFont(null, 100);
            changes = changesBeforeHero;
            Named<RadioButton>("CoverTab").IsChecked = true; await ReadyAsync(window);
            Check(covers.Items.Count == 2 && Named<TextBlock>("MatchCaption").Text == "Covers for", "Returning to Cover left heroes listed.");

            // A download that finishes after another thumbnail was chosen is ignored.
            gate = new();
            covers.SelectedIndex = 0; late = gate;
            covers.SelectedIndex = 1; await ReadyAsync(window);
            var chosen = preview.Source;
            late.SetResult(); await Task.Delay(100);
            Check(chosen is not null && ReferenceEquals(preview.Source, chosen), "A stale thumbnail download replaced the newer choice.");
            Click(window, "SaveButton"); await ReadyAsync(window);
            Check((await cache.LoadAsync(game.Id)).Cover!.Selection.GridId == 2 && changes == beforeCoverActions + 3, "Save used a superseded cover.");

            // A download that finishes after the game changed is neither shown nor saveable.
            gate = new(); late = gate;
            covers.SelectedIndex = 0;
            var count = handler.Count;
            Named<ComboBox>("GamePicker").SelectedIndex = 1; await ReadyAsync(window);
            late.SetResult(); gate = null; await Task.Delay(100);
            Check(preview.Source is null && !save.IsEnabled && covers.Items.Count == 0, "A stale download appeared on another game.");
            Check(handler.Count == count, "Changing games must not contact the network.");
            Check((await cache.LoadAsync(other.Id)) is { Cover: null, Spine: null }, "Stale work was saved to the wrong game.");

            // Ambiguous matches are never chosen automatically.
            Click(window, "SearchButton"); await ReadyAsync(window);
            Check(matches.Items.Count == 2 && matches.SelectedItem is null && covers.Items.Count == 0
                && Named<TextBlock>("StateTitle").Text == "Choose the matching game", "Ambiguous match was chosen automatically.");
            var before2 = requests.Count(path => path == "/thumb/one.png");
            matches.SelectedIndex = 1; await ReadyAsync(window);
            Check(covers.Items.Count == 2 && requests.Any(path => path.EndsWith("/grids/game/22", StringComparison.Ordinal)), "Choosing a match did not load its covers.");
            Layout(980, 700);
            await WaitUntilAsync(() => requests.Count(path => path == "/thumb/one.png") == before2 + 1, "The chosen match's covers stayed blank.");
            matches.SelectedIndex = 0; await ReadyAsync(window);
            Layout(980, 700);
            await WaitUntilAsync(() => requests.Count(path => path == "/thumb/one.png") == before2 + 2, "Switching match left the new covers blank.");

            Named<ComboBox>("GamePicker").SelectedIndex = 0; await ReadyAsync(window);
            handler.Respond = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return Json("{}"); };
            Click(window, "SearchButton");
            Check(Named<Button>("CancelWork").IsEnabled, "Picker cancellation missing.");
            Click(window, "CancelWork"); await ReadyAsync(window);
            Check(Named<TextBlock>("Status").Text.Contains("Cancelled"), "Picker cancel status missing.");
            Check((await cache.LoadAsync(game.Id)).Cover is not null, "Cancel discarded saved artwork.");

            var cancelled = false;
            handler.Respond = async (_, token) => { try { await Task.Delay(Timeout.Infinite, token); } catch (OperationCanceledException) { cancelled = true; throw; } return Json("{}"); };
            Click(window, "SearchButton");
            window.Close();
            await WaitUntilAsync(() => cancelled, "Closing the picker did not cancel its work.");
        }
        finally { window.Close(); }
        Check(!GameShelf.App.Controls.WindowTitleBarChrome.IsAttached(window),
            "Closing ArtworkWindow must detach title bar chrome.");
    }

    private static void Click(ArtworkWindow window, string name)
    {
        var control = (FrameworkElement)window.FindName(name);
        Check(control.IsEnabled, name + " disabled.");
        control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
    }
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
