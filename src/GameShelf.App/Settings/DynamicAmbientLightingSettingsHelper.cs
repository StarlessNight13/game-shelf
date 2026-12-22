using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>
/// Normalized Dynamic Ambient Lighting values shared by Shelf and Dock views.
/// Preview/rollback exposure: <see cref="SettingsWindow"/> stores these in the
/// transactional <see cref="UserSettings"/> draft, calls
/// <see cref="SettingsSession.Preview"/> on Preview and
/// <see cref="SettingsSession.SavePreviewAsync"/> on Save; Cancel/close calls
/// <see cref="SettingsSession.RollbackPreview"/> to restore the saved values.
/// Views read the current values from <see cref="SettingsSession.Current"/>
/// (or <see cref="From"/>) and never persist separately.
/// </summary>
internal readonly record struct DynamicAmbientLightingValues(
    bool Enabled,
    double IntensityPercent,
    double RadiusDip,
    double TransitionSpeedPercent)
{
    public static DynamicAmbientLightingValues Default => new(
        UserSettings.DefaultDynamicAmbientLightingEnabled,
        UserSettings.DefaultDynamicAmbientLightingIntensityPercent,
        UserSettings.DefaultDynamicAmbientLightingRadiusDip,
        UserSettings.DefaultDynamicAmbientLightingTransitionSpeedPercent);

    public static DynamicAmbientLightingValues From(UserSettings settings) =>
        new(
            settings.DynamicAmbientLightingEnabled,
            DynamicAmbientLightingSettingsHelper.NormalizeIntensityPercent(settings.DynamicAmbientLightingIntensityPercent),
            DynamicAmbientLightingSettingsHelper.NormalizeRadiusDip(settings.DynamicAmbientLightingRadiusDip),
            DynamicAmbientLightingSettingsHelper.NormalizeTransitionSpeedPercent(settings.DynamicAmbientLightingTransitionSpeedPercent));

    public DynamicAmbientLightingValues Normalized() => new(
        Enabled,
        DynamicAmbientLightingSettingsHelper.NormalizeIntensityPercent(IntensityPercent),
        DynamicAmbientLightingSettingsHelper.NormalizeRadiusDip(RadiusDip),
        DynamicAmbientLightingSettingsHelper.NormalizeTransitionSpeedPercent(TransitionSpeedPercent));

    public UserSettings ApplyTo(UserSettings settings)
    {
        var normalized = Normalized();
        return settings with
        {
            DynamicAmbientLightingEnabled = normalized.Enabled,
            DynamicAmbientLightingIntensityPercent = normalized.IntensityPercent,
            DynamicAmbientLightingRadiusDip = normalized.RadiusDip,
            DynamicAmbientLightingTransitionSpeedPercent = normalized.TransitionSpeedPercent
        };
    }
}

/// <summary>Normalization and draft helpers for Dynamic Ambient Lighting (appearance only).</summary>
internal static class DynamicAmbientLightingSettingsHelper
{
    public static double NormalizeIntensityPercent(double value) =>
        double.IsFinite(value)
            ? Math.Clamp(value, UserSettings.MinimumDynamicAmbientLightingIntensityPercent, UserSettings.MaximumDynamicAmbientLightingIntensityPercent)
            : UserSettings.DefaultDynamicAmbientLightingIntensityPercent;

    public static double NormalizeRadiusDip(double value) =>
        double.IsFinite(value)
            ? Math.Clamp(value, UserSettings.MinimumDynamicAmbientLightingRadiusDip, UserSettings.MaximumDynamicAmbientLightingRadiusDip)
            : UserSettings.DefaultDynamicAmbientLightingRadiusDip;

    public static double NormalizeTransitionSpeedPercent(double value) =>
        double.IsFinite(value)
            ? Math.Clamp(value, UserSettings.MinimumDynamicAmbientLightingTransitionSpeedPercent, UserSettings.MaximumDynamicAmbientLightingTransitionSpeedPercent)
            : UserSettings.DefaultDynamicAmbientLightingTransitionSpeedPercent;

    public static string FormatIntensityPercent(double value) => $"{NormalizeIntensityPercent(value):0}%";
    public static string FormatRadiusDip(double value) => $"{NormalizeRadiusDip(value):0} px";
    public static string FormatTransitionSpeedPercent(double value) => $"{NormalizeTransitionSpeedPercent(value):0}%";
}
