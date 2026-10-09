using GameShelf.Core.Catalog;

IGameLibrarySource source = new DemoGameLibrarySource();
var games = await source.ScanAsync();

Require(source.SourceId == "demo", "Demo source identifier is wrong.");
Require(games.Count >= 5, "Not enough sample cases for visual inspection.");
Require(games.All(g => g.IsDemo), "Sample provider must never imply real installed games.");
Require(games.All(g => !string.IsNullOrWhiteSpace(g.Id) && !string.IsNullOrWhiteSpace(g.Title)),
    "Each demo case must have an ID and title.");
Require(games.Select(g => g.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == games.Count,
    "Demo IDs must be unique.");
Require(games.All(g => g.LaunchTarget is null), "Demo entries must not contain launch targets.");

using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    await source.ScanAsync(cancellation.Token);
    throw new Exception("A cancelled scan must not return results.");
}
catch (OperationCanceledException)
{
    // Expected behavior.
}

Console.WriteLine($"PASS: demo library contract ({games.Count} sample entries).");

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
