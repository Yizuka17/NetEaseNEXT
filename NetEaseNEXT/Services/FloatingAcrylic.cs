using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace NetEaseNEXT.Services;

internal static class FloatingAcrylic
{
    private const double RemainingTransparency = .85;

    internal static double TintOpacity(double opacity) => 1 - (1 - opacity) * RemainingTransparency;

    internal static Brush WindowTint(SettingsStore settings, ElementTheme theme)
    {
        if (new AccessibilitySettings().HighContrast)
            return (Brush)Application.Current.Resources["SystemControlBackgroundChromeMediumLowBrush"];

        var value = settings.UsesSystemMaterial("Acrylic") ? AdjustableBackdrop.DefaultTransparency : AdjustableBackdrop.Normalize(settings.AcrylicTransparency);
        var blend = Math.Max(0, 1 - value / AdjustableBackdrop.DefaultTransparency);
        var opacity = TintOpacity((24 + 231 * blend) / 255);
        var alpha = (byte)Math.Round(255 * opacity);
        var shade = (byte)(theme == ElementTheme.Dark ? 44 : 249);
        return new SolidColorBrush(Color.FromArgb(alpha, shade, shade, shade));
    }
}
