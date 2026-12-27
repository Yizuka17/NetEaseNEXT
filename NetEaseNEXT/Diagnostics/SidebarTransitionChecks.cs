using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using NetEaseNEXT.Services;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private async Task RunSidebarTransitionChecksAsync(Action<string, bool, object?> check)
    {
        var oldAnimations = _settings.Animations;
        var oldPreview = _interactiveMotionPreview;
        var oldSize = AppWindow.Size;
        var oldMode = Nav.PaneDisplayMode;
        _sessionReady = true; _accountLoad?.Cancel(); _inboxCheck?.Cancel();
        _settings.Animations = true; ConfigureInterfaceMotion();
        _interactiveMotionPreview = true;
        try
        {
            RestoreWindow();
            await NavigateAsync("library");
            var selected = Nav.SelectedItem;
            _playlistId = 101;
            await NavigateAsync("playlist");
            _artistId = 301;
            await NavigateAsync("artist");
            check("The original sidebar entry stays selected through nested detail pages", selected is NavigationViewItem { Tag: "library" } && ReferenceEquals(selected, Nav.SelectedItem), null);
            OpenSidebarTarget("library");
            for (var attempt = 0; _view != "library" && attempt < 50; attempt++) await Task.Delay(20);
            check("Invoking that already selected entry returns directly from the artist page", _view == "library", null);
            foreach (var height in new[] { 1600, 1100 })
            foreach (var mode in new[] { NavigationViewPaneDisplayMode.LeftCompact, NavigationViewPaneDisplayMode.Left })
            {
                AppWindow.Resize(new(1280, height));
                Nav.PaneDisplayMode = mode; Nav.IsPaneOpen = mode == NavigationViewPaneDisplayMode.Left;
                Nav.SelectedItem = Nav.MenuItems[5]; await Task.Delay(700);
                var samples = new List<object>(); var failures = 0;
                foreach (var index in new[] { 6, 7, 6, 0, 6, 1, 7, 5 })
                {
                    var previous = _sidebarSelectionMotion.Y;
                    Nav.SelectedItem = Nav.MenuItems[index];
                    await Task.Delay(80);
                    var visual = ElementCompositionPreview.GetElementVisual(SidebarSelectionIndicator);
                    var scale = visual.TryGetAnimationController("Scale") != null;
                    var move = visual.TryGetAnimationController("Translation") != null;
                    samples.Add(new { index, _view, previous, target = _sidebarSelectionMotion.Y, scale, move, _sidebarSelectionMotion.ScrollBound, visible = SidebarSelectionIndicator.Visibility.ToString() });
                    if (!scale || !move) failures++;
                    await Task.Delay(FluentMotion.Duration + TimeSpan.FromMilliseconds(60));
                }
                check($"{mode} {height}px downloads and queue retain their selection transition", failures == 0, samples);
                foreach (var target in new[] { Nav.SettingsItem, Nav.MenuItems[5] })
                {
                    var start = _sidebarSelectionMotion.Y - (_sidebarSelectionMotion.Scroll?.VerticalOffset ?? 0);
                    Nav.SelectedItem = target;
                    await Task.Delay(80);
                    var end = _sidebarSelectionMotion.Y - (_sidebarSelectionMotion.Scroll?.VerticalOffset ?? 0);
                    var clip = ((RectangleGeometry)SidebarSelectionClip.Clip).Rect;
                    var visual = ElementCompositionPreview.GetElementVisual(SidebarSelectionIndicator);
                    check($"{mode} {height}px {target} keeps the full indicator path visible",
                        visual.TryGetAnimationController("Scale") != null && clip.Top <= Math.Min(start, end)
                        && clip.Bottom >= Math.Max(start, end) + SidebarSelectionIndicator.Height, new { start, end, clip });
                    await Task.Delay(FluentMotion.Duration);
                    check("The indicator returns to its selected viewport", ((RectangleGeometry)SidebarSelectionClip.Clip).Rect == _sidebarViewport, null);
                }
            }
        }
        finally
        {
            _interactiveMotionPreview = oldPreview; _settings.Animations = oldAnimations;
            ConfigureInterfaceMotion(); Nav.PaneDisplayMode = oldMode; AppWindow.Resize(oldSize);
        }
    }
}
