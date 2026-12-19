namespace GameShelf.Core.Settings;

/// <summary>Color source for the shared Aurora ambient lighting.</summary>
public enum DockAuroraColorMode
{
    Rgb = 0,
    GameIconColors = 1,
    SystemAccent = 2,
    CustomColors = 3
}

/// <summary>How Aurora colors move while the game is starting.</summary>
public enum DockAuroraColorMovement
{
    Static = 0,
    Flowing = 1,
    Breathing = 2
}
