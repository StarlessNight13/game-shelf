using System.Globalization;
using System.IO;
using GameShelf.Core.Catalog;
using GameShelf.Core.Discovery;

namespace GameShelf.App.Launching;

// Only the validated builder creates execution requests. No artwork, title or legacy LaunchTarget is used.
internal abstract record LaunchRequest
{
    internal sealed record Protocol(string Uri, string Scheme) : LaunchRequest;
    internal sealed record StoreApplication(string Aumid) : LaunchRequest;
    internal sealed record Executable(string Path, string WorkingDirectory) : LaunchRequest
    {
        /// <summary>Set only after Windows reported that this executable requires elevation; shows the UAC prompt.</summary>
        internal bool Elevated { get; init; }
    }

    internal static async Task<LaunchRequest> CreateAsync(GameEntry game, CancellationToken token, string? executableOverride = null)
    {
        var original = await CreateDefaultAsync(game, token).ConfigureAwait(false);
        if (executableOverride is null) return original;
        var path = await ManualGameLibrarySource.ValidateExecutableAsync(executableOverride, token).ConfigureAwait(false);
        return new Executable(path, System.IO.Path.GetDirectoryName(path)!);
    }

    private static async Task<LaunchRequest> CreateDefaultAsync(GameEntry game, CancellationToken token)
    {
        if (game.IsDemo || game.Installation is not { } installation) throw Invalid();
        if (installation.State == InstallationState.Missing) throw new LaunchValidationException(LaunchOutcome.Missing);
        if (installation.State != InstallationState.Installed) throw new LaunchValidationException(LaunchOutcome.Incomplete);
        // Paths are local discovery facts, not executable instructions. Check removals since discovery.
        if (!Directory.Exists(installation.InstallDirectory)) throw new LaunchValidationException(LaunchOutcome.Missing);
        switch (installation.SourceId)
        {
            case "steam":
                if (!uint.TryParse(installation.PlatformId, NumberStyles.None, CultureInfo.InvariantCulture, out var appId)
                    || appId == 0 || installation.PlatformId != appId.ToString(CultureInfo.InvariantCulture)
                    || game.Id != "steam:" + installation.PlatformId) throw Invalid();
                return new Protocol("steam://run/" + installation.PlatformId, "steam");
            case "epic":
                if (!Identifier(installation.PlatformId, 256) || installation.EpicIdentity is not { } epic
                    || !Identifier(epic.NamespaceId, 128) || !Identifier(epic.CatalogItemId, 128)
                    || game.Id != "epic:" + Uri.EscapeDataString(installation.PlatformId)) throw Invalid();
                return new Protocol("com.epicgames.launcher://apps/" + Uri.EscapeDataString(
                    epic.NamespaceId + ":" + epic.CatalogItemId + ":" + installation.PlatformId)
                    + "?action=launch&silent=true", "com.epicgames.launcher");
            case "xbox":
                var pieces = installation.PlatformId.Split('!');
                if (pieces.Length != 2 || !Identifier(pieces[0], 256) || !Identifier(pieces[1], 64, underscore: false)
                    || game.Id != "xbox:" + installation.PlatformId.ToLowerInvariant()) throw Invalid();
                return new StoreApplication(installation.PlatformId);
            case "manual":
                if (installation.UserSelectedExecutable is not { } selected) throw Invalid();
                var path = await ManualGameLibrarySource.ValidateExecutableAsync(selected, token).ConfigureAwait(false);
                if (game.Id != ManualGameLibrarySource.Identity(path) || installation.PlatformId != game.Id
                    || !string.Equals(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetFullPath(installation.InstallDirectory), StringComparison.OrdinalIgnoreCase))
                    throw Invalid();
                return new Executable(path, System.IO.Path.GetDirectoryName(path)!);
            default: throw Invalid();
        }
    }

    private static bool Identifier(string? value, int maximum, bool underscore = true)
        => !string.IsNullOrEmpty(value) && value.Length <= maximum
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' || underscore && c == '_')
            && value.Any(char.IsAsciiLetterOrDigit);

    private static LaunchValidationException Invalid() => new(LaunchOutcome.InvalidTarget);
}

internal sealed class LaunchValidationException(LaunchOutcome outcome) : Exception
{
    internal LaunchOutcome Outcome { get; } = outcome;
}

internal interface ILaunchExecutor
{
    Task ExecuteAsync(LaunchRequest request, CancellationToken cancellationToken);
}

/// <summary>Optional executor extension reporting observed OS process identity for status/focus.</summary>
internal interface ILaunchEvidenceExecutor : ILaunchExecutor
{
    Task<LaunchProcessEvidence?> ExecuteWithEvidenceAsync(LaunchRequest request, CancellationToken cancellationToken);
}
