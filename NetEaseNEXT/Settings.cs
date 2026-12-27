using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using NetEaseNEXT.Services;
using Windows.Storage.Pickers;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private void UpdateAppIcon()
    {
        if (_exiting) return;
        var path = ShellAppearance.IconPath();
        if (File.Exists(path))
        {
            ApplicationIdentity.UpdateIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), path);
            AppWindow.SetIcon(path); _tray?.SetIcon(path); _tray?.UpdateMenuTheme();
        }
    }
    private bool _loadingOutputs;
    private async Task LoadOutputsAsync(CancellationToken ct)
    {
        _loadingOutputs = true;
        try
        {
            var fonts = LoadFontsAsync(ct);
            SettingsVolume.Value = _settings.Volume * 100;
            var devices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Media.Devices.MediaDevice.GetAudioRenderSelector()).AsTask(ct);
            ct.ThrowIfCancellationRequested(); OutputCombo.Items.Clear();
            OutputCombo.Items.Add(new ComboBoxItem { Content = "系统默认", Tag = "" });
            foreach (var device in devices) OutputCombo.Items.Add(new ComboBoxItem { Content = device.Name, Tag = device.Id });
            SelectTag(OutputCombo, _settings.AudioDeviceId);
            await fonts;
        }
        finally { _loadingOutputs = false; }
    }
    private async void Output_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (!_ready || _loadingOutputs) return;
        try { var id = Tag(OutputCombo); await _playback.SetOutputAsync(id); _settings.AudioDeviceId = id; SaveSettings(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }
    private void SettingsVolume_Changed(object sender, RangeBaseValueChangedEventArgs args) { if (_ready && !_loadingOutputs) { _playback.SetVolume(args.NewValue / 100); _appearanceTimer.Stop(); _appearanceTimer.Start(); } }
    private async void SystemAudio_Click(object sender, RoutedEventArgs args) => await OpenSystemAudioAsync();
    private readonly DispatcherTimer _appearanceTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private string _appliedFont = "";
    private static void SelectTag(ComboBox combo, string value) => combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == value) ?? combo.Items[0];
    private static string Tag(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    private void InitializeFonts()
    {
        _settings.TextFontSize = double.IsFinite(_settings.TextFontSize) ? Math.Clamp(_settings.TextFontSize, 12, 22) : 14;
        _settings.TextFontWeight = _settings.TextFontWeight is 400 or 500 or 600 or 700 ? _settings.TextFontWeight : 400;
        FontSizeBox.Value = _settings.TextFontSize;
        SelectTag(FontWeightCombo, _settings.TextFontWeight.ToString());
        FontCombo.ItemsSource = new[] { _settings.FontFamily, "Segoe UI", "Microsoft YaHei UI" }.Distinct().ToArray();
        FontCombo.SelectedItem = _settings.FontFamily;
        FontCombo.DropDownClosed += (_, _) => ApplyPendingFonts();
        _tray.FontsChanged += () => { InvalidateFonts(); if (!_hidden && _view == "settings") _ = RefreshFontsAsync(); };
        _appearanceTimer.Tick += (_, _) => FlushAppearanceSettings();
    }
    private bool _fontsLoaded, _loadingFonts;
    private Task<string[]>? _fontEnumeration;
    private string[]? _pendingFontFamilies;
    private void InvalidateFonts() { _fontsLoaded = false; _fontEnumeration = null; _pendingFontFamilies = null; }
    private void ApplyPendingFonts()
    {
        if (_hidden || FontCombo.IsDropDownOpen || _pendingFontFamilies is not { } families) return;
        _pendingFontFamilies = null;
        _loadingFonts = true;
        try { FontCombo.ItemsSource = families.Prepend(_settings.FontFamily).Distinct().ToArray(); FontCombo.SelectedItem = _settings.FontFamily; }
        finally { _loadingFonts = false; }
    }
    private async Task RefreshFontsAsync()
    {
        if (_loadingFonts) return;
        InvalidateFonts();
        try { await LoadFontsAsync(CancellationToken.None); }
        catch (Exception ex) { ShowError(ex.Message); }
    }
    private async void RefreshFonts_Click(object sender, RoutedEventArgs args) => await RefreshFontsAsync();
    private async void ChooseFont_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(".ttf"); picker.FileTypeFilter.Add(".otf"); picker.FileTypeFilter.Add(".ttc");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync(); if (file == null) return;
            _settings.FontFamily = await ImportFontSourceAsync(file.Path); ApplyFont(); SaveSettings();
            await RefreshFontsAsync();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
    private static async Task<string> ImportFontSourceAsync(string selectedPath)
    {
        var bytes = await File.ReadAllBytesAsync(selectedPath); if (bytes.Length > 64 * 1024 * 1024) throw new InvalidDataException("字体文件过大");
        using var fonts = new CanvasFontSet(new Uri(Path.GetFullPath(selectedPath)));
        var names = fonts.Fonts.FirstOrDefault()?.FamilyNames;
        var family = names != null && names.TryGetValue("en-us", out var english) ? english : names?.Values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(family)) throw new InvalidDataException("无法读取字体名称");
        // XAML does not resolve file:// fonts. Use an app-data URI in MSIX,
        // or an application-relative writable folder in portable deployments.
        var directory = ApplicationIdentity.IsPackaged ? Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "Fonts") : Path.Combine(AppContext.BaseDirectory, "UserFonts");
        Directory.CreateDirectory(directory);
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) + Path.GetExtension(selectedPath).ToLowerInvariant();
        var path = Path.Combine(directory, name); if (!File.Exists(path)) await File.WriteAllBytesAsync(path, bytes);
        return (ApplicationIdentity.IsPackaged ? "ms-appdata:///local/Fonts/" : "ms-appx:///UserFonts/") + name + "#" + family;
    }
    private async Task LoadFontsAsync(CancellationToken ct)
    {
        if (_fontsLoaded) { ApplyPendingFonts(); return; }
        var enumeration = _fontEnumeration ??= Task.Run(() => SystemFonts.Enumerate(CancellationToken.None));
        string[] families;
        try { families = await enumeration.WaitAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch { return; }
        ct.ThrowIfCancellationRequested();
        if (!ReferenceEquals(enumeration, _fontEnumeration)) return;
        _pendingFontFamilies = families; _fontsLoaded = true;
        ApplyPendingFonts();
    }
    private void Setting_Changed(object sender, RoutedEventArgs args)
    {
        if (!_ready) return;
        _settings.CloseToTray = TrayToggle.IsOn; _settings.Animations = AnimationToggle.IsOn;
        if (!_settings.Animations) StopInterfaceMotion();
        _settings.Backdrop = Tag(BackdropCombo); _settings.Theme = Tag(ThemeCombo);
        SaveSettings(); ApplyAppearance();
    }
    private void SaveSettings() { if (_runningSmokeTest) return; try { _settings.Save(); } catch (Exception ex) { ShowError(ex.Message); } }
    private void Font_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (!_ready || _loadingFonts || FontCombo.SelectedItem is not string family) return;
        _settings.FontFamily = family; ApplyFont(); SaveSettings();
    }
    private void ApplyFont()
    {
        _appliedFont = _settings.FontFamily;
        var family = new FontFamily(_settings.FontFamily);
        Application.Current.Resources["ContentControlThemeFontFamily"] = family;
        ApplyTextFont(FontHost, family);
        FontHost.FontFamily = family;
        FontHost.FontSize = _settings.TextFontSize;
        FontHost.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)_settings.TextFontWeight };
    }
    private sealed class TextMetrics(double size, ushort weight)
    {
        public double Size = size, AppliedSize = size;
        public ushort Weight = weight;
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DependencyObject, TextMetrics> _textMetrics = new();
    private static object? TextStyleValue(Style? style, DependencyProperty property)
    {
        for (; style != null; style = style.BasedOn)
            if (style.Setters.OfType<Setter>().FirstOrDefault(s => s.Property == property) is { } setter) return setter.Value;
        return null;
    }
    private void SetTextBaseSize(TextBlock text, double size)
    {
        var metrics = _textMetrics.GetValue(text, _ => new TextMetrics(size, text.FontWeight.Weight));
        metrics.Size = size; text.FontSize = metrics.AppliedSize = size * _settings.TextFontSize / 14;
    }
    private void FontSize_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || !double.IsFinite(args.NewValue)) return;
        _settings.TextFontSize = Math.Clamp(args.NewValue, 12, 22); ApplyFont(); SaveSettings();
    }
    private void FontWeight_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (!_ready || !int.TryParse(Tag(FontWeightCombo), out var weight)) return;
        _settings.TextFontWeight = weight; ApplyFont(); SaveSettings();
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, object> _typographyLoaded = new();
    private readonly HashSet<DependencyObject> _typographyApplying = [];
    private void TextWeightChanged(DependencyObject sender, DependencyProperty property)
    {
        if (_hidden) return;
        var weight = new Windows.UI.Text.FontWeight { Weight = (ushort)_settings.TextFontWeight };
        if (sender is TextBlock text && !text.Text.Any(c => c is >= '\uE000' and <= '\uF8FF') && text.FontWeight.Weight < weight.Weight) text.FontWeight = weight;
        else if (sender is Control control && control.FontWeight.Weight < weight.Weight) control.FontWeight = weight;
        else if (sender is ContentPresenter presenter && presenter.FontWeight.Weight < weight.Weight) presenter.FontWeight = weight;
    }
    private void Typography_Loaded(object sender, RoutedEventArgs args) => ApplyTextFont((DependencyObject)sender, new FontFamily(_settings.FontFamily));
    private void ApplyTextFont(DependencyObject element, FontFamily family)
    {
        if (element is FrameworkElement framework && element is not IconElement && _typographyLoaded.TryAdd(framework, new object()))
        {
            framework.Loaded += Typography_Loaded;
            if (element is TextBlock) framework.RegisterPropertyChangedCallback(TextBlock.FontWeightProperty, TextWeightChanged);
            else if (element is Control) framework.RegisterPropertyChangedCallback(Control.FontWeightProperty, TextWeightChanged);
            else if (element is ContentPresenter) framework.RegisterPropertyChangedCallback(ContentPresenter.FontWeightProperty, TextWeightChanged);
        }
        if (!_typographyApplying.Add(element)) return;
        try
        {
        // Icon controls render private-use glyphs; their internal text must keep
        // the symbol font even when the user's content font changes.
        if (element is IconElement) return;
        // InfoBar and other native templates also use private-use characters
        // directly in TextBlocks, without an IconElement ancestor.
        if (element is TextBlock symbol && symbol.Text.Any(c => c is >= '\uE000' and <= '\uF8FF'))
        {
            symbol.FontFamily = IconFonts.FrameworkSymbols;
            symbol.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
            return;
        }
        if (element is TextBlock text)
        {
            if (text.IsTextSelectionEnabled)
            {
                PrepareNativeFlyout(text.ContextFlyout);
                PrepareNativeFlyout(text.SelectionFlyout);
            }
            var metrics = _textMetrics.GetValue(text, _ => new TextMetrics(
                text.ReadLocalValue(TextBlock.FontSizeProperty) is double localSize ? localSize : TextStyleValue(text.Style, TextBlock.FontSizeProperty) is double styleSize ? styleSize : 14,
                text.ReadLocalValue(TextBlock.FontWeightProperty) is Windows.UI.Text.FontWeight localWeight ? localWeight.Weight : TextStyleValue(text.Style, TextBlock.FontWeightProperty) is Windows.UI.Text.FontWeight styleWeight ? styleWeight.Weight : (ushort)400));
            // Lyrics/player headings may change their base size responsively.
            if (Math.Abs(text.FontSize - metrics.AppliedSize) > .01 && text.ReadLocalValue(TextBlock.FontSizeProperty) is double explicitSize)
                metrics.Size = explicitSize;
            text.FontFamily = family;
            text.FontSize = metrics.AppliedSize = metrics.Size * _settings.TextFontSize / 14;
            text.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)Math.Max(metrics.Weight, _settings.TextFontWeight) };
        }
        else if (element is ContentPresenter presenter)
        {
            var metrics = _textMetrics.GetValue(presenter, _ => new TextMetrics(presenter.FontSize,
                presenter.ReadLocalValue(ContentPresenter.FontWeightProperty) is Windows.UI.Text.FontWeight localWeight ? localWeight.Weight : (ushort)400));
            presenter.FontFamily = family;
            presenter.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)Math.Max(metrics.Weight, _settings.TextFontWeight) };
        }
        else if (element is Control control)
        {
            var metrics = _textMetrics.GetValue(control, _ => new TextMetrics(control.FontSize,
                control.ReadLocalValue(Control.FontWeightProperty) is Windows.UI.Text.FontWeight localWeight ? localWeight.Weight : TextStyleValue(control.Style, Control.FontWeightProperty) is Windows.UI.Text.FontWeight styleWeight ? styleWeight.Weight : (ushort)400));
            control.FontFamily = family;
            control.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)Math.Max(metrics.Weight, _settings.TextFontWeight) };
            if (control is ListViewBase list) { list.ContainerContentChanging -= TypographyContainerContentChanging; list.ContainerContentChanging += TypographyContainerContentChanging; }
            if (control is ToolTip ownTip) PrepareFloatingToolTip(ownTip);
            var tooltip = ToolTipService.GetToolTip(control);
            if (tooltip is string label && label.Length > 0) tooltip = SetFloatingToolTip(control, label);
            if (tooltip is ToolTip tip && !ReferenceEquals(tip, control)) { PrepareFloatingToolTip(tip); ApplyTextFont(tip, family); }
            PrepareNativeFlyout(control.ContextFlyout);
            if (control is TextBox input) PrepareNativeFlyout(input.SelectionFlyout);
            if (control is AppBarButton button) PrepareNativeFlyout(button.Flyout);
            if (control is ComboBox combo) ApplySelectorMaterial(combo);
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++) ApplyTextFont(VisualTreeHelper.GetChild(element, index), family);

        }
        finally { _typographyApplying.Remove(element); }
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, object> _popupTypographyScrollers = new();
    private void PopupTypographyScrolled(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (!_hidden && sender is ScrollViewer { IsLoaded: true } scroll && !args.IsIntermediate) ApplyTextFont(scroll, new FontFamily(_settings.FontFamily));
    }
    private void TypographyContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (_hidden || args.InRecycleQueue) return;
        ApplyTextFont(args.ItemContainer, new FontFamily(_settings.FontFamily));
        if (args.Phase == 0) args.RegisterUpdateCallback(1, TypographyContainerContentChanging);
    }
    private void Transparency_Changed(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (!_ready || _updating || !TransparencySlider.IsEnabled) return;
        if (_settings.Backdrop == "Acrylic") { _settings.AcrylicTransparency = args.NewValue; _settings.AcrylicSystemMaterial = false; }
        else { _settings.MicaTransparency = args.NewValue; _settings.MicaSystemMaterial = false; }
        ApplyMaterial(Root.ActualTheme);
        _appearanceTimer.Stop(); _appearanceTimer.Start();
    }
    private void FlushAppearanceSettings()
    {
        if (!_appearanceTimer.IsEnabled) return;
        _appearanceTimer.Stop(); SaveSettings();
    }
    private void ApplyAppearance()
    {
        ConfigureInterfaceMotion();
        FontHost.RequestedTheme = PreferredAppTheme;
        Root.RequestedTheme = PreferredAppTheme;
        ApplyFont();
        Root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ApplyMaterial(PreferredAppTheme);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Root.ActualTheme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        UpdateAppIcon();
    }
    private void ApplyMaterial(ElementTheme theme)
    {
        var supported = _settings.Backdrop == "Acrylic" ? DesktopAcrylicController.IsSupported() : _settings.Backdrop is "Mica" or "MicaAlt" && MicaController.IsSupported();
        var transparency = AdjustableBackdrop.Normalize(_settings.Backdrop == "Acrylic" ? _settings.AcrylicTransparency : _settings.MicaTransparency);
        var systemDefaults = _settings.UsesSystemMaterial(_settings.Backdrop);
        try
        {
            if (!supported) SystemBackdrop = null;
            else if (SystemBackdrop is AdjustableBackdrop current && current.Kind == _settings.Backdrop) current.Update(transparency, systemDefaults, theme);
            else SystemBackdrop = new AdjustableBackdrop(_settings.Backdrop, transparency, systemDefaults, theme);
        }
        catch (Exception ex) { Log.Write(ex); SystemBackdrop = null; supported = false; }
        // Below the preset, blend the native material toward the solid page color.
        // Increasing the controller tint directly can flatten Mica in a single step.
        var solidBlend = (SystemBackdrop as AdjustableBackdrop)?.SolidBlend ?? 1;
        SolidLayer.Opacity = solidBlend;
        SolidLayer.Visibility = solidBlend > 0 ? Visibility.Visible : Visibility.Collapsed;
        var atDefault = systemDefaults || transparency == AdjustableBackdrop.DefaultTransparency;
        _updating = true;
        TransparencySlider.Value = atDefault ? AdjustableBackdrop.DefaultTransparency : transparency;
        _updating = false;
        var label = _settings.Backdrop.StartsWith("Mica") ? "壁纸融合度" : "透明度";
        MaterialCaption.Text = label; Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TransparencySlider, label);
        TransparencySlider.IsEnabled = supported;
        ResetMaterialButton.IsEnabled = supported && !atDefault;
        TransparencyValue.Text = !supported ? "" : atDefault ? $"{AdjustableBackdrop.DefaultTransparency:0}%（系统默认）" : $"{transparency:0}%";
        MaterialHint.Text = !supported && _settings.Backdrop != "Solid" ? "当前系统不支持此材质，已使用纯色背景"
            : _settings.Backdrop == "Acrylic" ? "窗口未激活或系统关闭透明效果时，会使用纯色背景。" : "";
        MaterialHint.Visibility = MaterialHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyFloatingMaterials();
    }
    private void ResetMaterial_Click(object sender, RoutedEventArgs args)
    {
        if (_settings.Backdrop == "Acrylic") _settings.AcrylicSystemMaterial = true; else _settings.MicaSystemMaterial = true;
        _appearanceTimer.Stop(); SaveSettings(); ApplyMaterial(Root.ActualTheme);
    }
    private async void ChooseFolder_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync(); if (folder == null) return;
            var probe = Path.Combine(folder.Path, ".NetEaseNEXT-" + Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(probe, ""); File.Delete(probe);
            if ((string)((Button)sender).Tag == "cache")
            {
                await _api.SetCacheDirectoryAsync(folder.Path); _settings.CacheDirectory = folder.Path;
                Artwork.CacheDirectory = folder.Path; CachePath.Text = folder.Path;
            }
            else { _settings.DownloadDirectory = folder.Path; DownloadPath.Text = folder.Path; }
            SaveSettings();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
