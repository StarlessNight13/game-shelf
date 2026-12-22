namespace GameShelf.Core.Settings;

public enum LayoutMode
{
    Shelf = 0,
    // Values 1 (removed Action Bubble mode) and 3 (never shipped Carousel mode) are retired.
    // Saved settings holding them migrate to Shelf; do not reuse these values.
    Dock = 2
}
