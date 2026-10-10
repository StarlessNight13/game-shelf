using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
                CheckCredentials();
                await CheckPickerAsync(root);
                Console.WriteLine("Artwork HTTP, bounds, cancellation, cache/offline, credentials and picker checks passed.");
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
        File.WriteAllBytes(facePath, [1, 2, 3]);
        Check((await cache.LoadAsync(id)) is { Cover: null, HasError: true }, "Broken cache must use fallback.");
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode(CreateImage(5000, 1, 1))));
        await ExpectAsync<InvalidDataException>(() => Task.Run(() => ArtworkImage.Decode([137, 80, 78, 71, 13, 10, 26, 10, 0])));
    }

    private static void CheckCredentials()
    {
        var target = "GameShelf/Tests/" + Guid.NewGuid().ToString("N");
        var keys = new WindowsArtworkKeyStore(target);
        try
        {
            Check(keys.Read() is null, "New credential should be absent.");
            keys.Save(TestKey);
            Check(new WindowsArtworkKeyStore(target).Read() == TestKey, "Windows credential roundtrip failed.");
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
        var window = new ArtworkWindow([game], cache, new SteamGridDbClient(http, () => TestKey), new WindowsArtworkKeyStore("GameShelf/Tests/unused"));
        var changes = 0;
        window.ArtworkChanged += (_, _) => changes++;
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
            await cache.SaveAsync($"demo-{i:00}", ArtworkFace.Spine, CreateImage(100, 860, i), ArtworkFit.CenterCrop);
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
