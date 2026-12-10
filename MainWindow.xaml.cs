using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GpgRatioLauncher;

public partial class MainWindow : Window
{
    private const double ExpanderExtraHeight = 195;

    private readonly CliLaunchOptions _cliOptions;
    private readonly LauncherSettings _settings;
    private readonly GameLauncherService _launcherService = new();

    private List<MonitorInfo> _monitors = [];
    private List<DisplayModeOption> _allModes = [];
    private List<DisplayModeOption> _presets = [];
    private readonly Dictionary<(int W, int H, string Ratio), Border> _presetCards = [];

    private DisplayModeOption? _selectedPresetOverride;
    private bool _isSuppressingSelection;
    private bool _isLaunching;
    private double _heightAddedByExpander;
    private CancellationTokenSource? _launchCts;

    public MainWindow(CliLaunchOptions cliOptions)
    {
        InitializeComponent();
        _cliOptions = cliOptions;
        _settings = LauncherSettings.Load();

        if (!string.IsNullOrWhiteSpace(_cliOptions.Uri))
        {
            _settings.LaunchUri = _cliOptions.Uri!;
        }

        UriTextBox.Text = _settings.LaunchUri;
        RestoreDelayBox.Text = _settings.RestoreDelaySeconds.ToString("0.0");
        TimeoutBox.Text = _settings.TimeoutSeconds.ToString();

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        LoadMonitorsAndModes();
        AppendLog($"Service.log 경로: {GameLauncherService.ServiceLogPath}");

        if (_cliOptions.AutoLaunch)
        {
            if (_cliOptions.Width.HasValue && _cliOptions.Height.HasValue)
            {
                SelectResolution(_cliOptions.Width.Value, _cliOptions.Height.Value);
            }

            await StartLaunchAsync();

            if (_cliOptions.AutoExit)
            {
                Close();
            }
        }
    }

    private void LoadMonitorsAndModes()
    {
        _isSuppressingSelection = true;
        _selectedPresetOverride = null;
        try
        {
            _monitors = DisplayManager.GetMonitors();
            MonitorCombo.ItemsSource = _monitors;

            MonitorInfo? selectedMonitor = null;
            if (!string.IsNullOrWhiteSpace(_settings.TargetMonitorDevice))
            {
                selectedMonitor = _monitors.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, _settings.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase));
            }
            selectedMonitor ??= _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();

            MonitorCombo.SelectedItem = selectedMonitor;

            if (selectedMonitor is not null)
            {
                LoadModesForMonitor(selectedMonitor);
            }
        }
        finally
        {
            _isSuppressingSelection = false;
        }

        UpdateLaunchButtonLabel();
    }

    private void LoadModesForMonitor(MonitorInfo monitor)
    {
        CurrentMonitorBadge.Text =
            $"{monitor.DeviceName.Replace(@"\\.\", "")} · {monitor.CurrentWidth}×{monitor.CurrentHeight} @{monitor.CurrentFrequency}Hz";

        _allModes = DisplayManager.GetSupportedModes(monitor.DeviceName);
        _presets = DisplayManager.BuildRatioPresets(_allModes, monitor);

        ResolutionCombo.ItemsSource = _allModes;
        BuildPresetCards();

        int targetW = _cliOptions.Width ?? _settings.SelectedWidth;
        int targetH = _cliOptions.Height ?? _settings.SelectedHeight;

        var match = _allModes.FirstOrDefault(m => m.Width == targetW && m.Height == targetH)
                    ?? _presets.FirstOrDefault(p => p.IsSupported && p.RatioGroup == "16:9")
                    ?? _presets.FirstOrDefault(p => p.IsSupported)
                    ?? _allModes.FirstOrDefault();

        if (match is not null)
        {
            ResolutionCombo.SelectedItem = match;
            HighlightSelectedPreset(match);
        }
    }

    private void BuildPresetCards()
    {
        PresetPanel.Children.Clear();
        _presetCards.Clear();

        foreach (var preset in _presets)
        {
            var card = CreatePresetCard(preset);
            _presetCards[(preset.Width, preset.Height, preset.RatioGroup)] = card;
            PresetPanel.Children.Add(card);
        }
    }

    private Border CreatePresetCard(DisplayModeOption preset)
    {
        double ratio = (double)preset.Width / preset.Height;
        double previewH = 18;
        double previewW = LauncherSettings.Clamp(previewH * ratio, 16, 46);

        var previewRect = new Rectangle
        {
            Width = previewW,
            Height = previewH,
            RadiusX = 4,
            RadiusY = 4,
            Stroke = preset.IsSupported
                ? new SolidColorBrush(Color.FromRgb(65, 133, 30))
                : new SolidColorBrush(Color.FromRgb(138, 166, 114)),
            StrokeThickness = 1.8,
            Fill = new SolidColorBrush(Color.FromRgb(247, 255, 232)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 6)
        };

        var ratioText = new TextBlock
        {
            Text = preset.RatioGroup,
            FontSize = 15.5,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextPrimaryBrush")
        };

        var resText = new TextBlock
        {
            Text = preset.IsSupported ? preset.ResolutionText : $"{preset.ResolutionText} (미등록)",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = preset.IsSupported
                ? (Brush)FindResource("TextPrimaryBrush")
                : (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 2, 0, 0)
        };

        var subText = new TextBlock
        {
            Text = preset.IsSupported
                ? (string.IsNullOrEmpty(preset.RatioSubtitle)
                    ? preset.MetaText
                    : $"{preset.RatioSubtitle} · {preset.Frequency}Hz")
                : "NVIDIA 사용자 정의 필요",
            FontSize = 10.5,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var stack = new StackPanel();
        stack.Children.Add(previewRect);
        stack.Children.Add(ratioText);
        stack.Children.Add(resText);
        stack.Children.Add(subText);

        var border = new Border
        {
            Margin = new Thickness(4),
            Padding = new Thickness(12, 9, 12, 9),
            CornerRadius = new CornerRadius(15),
            Background = preset.IsSupported
                ? (Brush)FindResource("TileBgBrush")
                : new SolidColorBrush(Color.FromRgb(242, 249, 233)),
            BorderBrush = (Brush)FindResource("TileBorderBrush"),
            BorderThickness = new Thickness(2, 2, 2, 4),
            Cursor = Cursors.Hand,
            Opacity = preset.IsSupported ? 1.0 : 0.82,
            Tag = preset,
            Child = stack
        };

        border.MouseEnter += (_, _) =>
        {
            if (!IsCardSelected(border))
            {
                border.Background = (Brush)FindResource("TileHoverBrush");
            }
        };

        border.MouseLeave += (_, _) =>
        {
            if (!IsCardSelected(border))
            {
                border.Background = preset.IsSupported
                    ? (Brush)FindResource("TileBgBrush")
                    : new SolidColorBrush(Color.FromRgb(242, 249, 233));
            }
        };

        border.MouseLeftButtonDown += async (_, args) =>
        {
            if (_isLaunching)
            {
                return;
            }

            if (preset.IsSupported)
            {
                SelectResolution(preset.Width, preset.Height);
                if (args.ClickCount == 2)
                {
                    await StartLaunchAsync();
                }
            }
            else
            {
                _selectedPresetOverride = preset;
                HighlightSelectedPreset(preset);
                UpdateLaunchButtonLabel();

                if (args.ClickCount == 2)
                {
                    ShowCustomResolutionGuide(preset);
                }
            }
        };

        return border;
    }

    private DisplayModeOption? GetActiveTargetMode()
    {
        return _selectedPresetOverride ?? (ResolutionCombo.SelectedItem as DisplayModeOption);
    }

    private bool IsCardSelected(Border card)
    {
        var sel = GetActiveTargetMode();
        if (sel is null || card.Tag is not DisplayModeOption tag)
        {
            return false;
        }

        return sel.Width == tag.Width && sel.Height == tag.Height && sel.RatioGroup == tag.RatioGroup;
    }

    private void HighlightSelectedPreset(DisplayModeOption? selected)
    {
        var selectedBrush = (Brush)FindResource("SelectedTileBrush");
        var selectedBorder = (Brush)FindResource("SelectedBorderBrush");
        var tileBg = (Brush)FindResource("TileBgBrush");
        var tileBorder = (Brush)FindResource("TileBorderBrush");
        var tileBgUnsupported = new SolidColorBrush(Color.FromRgb(242, 249, 233));

        foreach (var kv in _presetCards)
        {
            bool isMatch = selected is not null &&
                           kv.Key.W == selected.Width &&
                           kv.Key.H == selected.Height &&
                           kv.Key.Ratio == selected.RatioGroup;

            bool isSupported = kv.Value.Tag is DisplayModeOption opt && opt.IsSupported;
            kv.Value.BorderBrush = isMatch ? selectedBorder : tileBorder;
            kv.Value.BorderThickness = new Thickness(2, 2, 2, 4);
            kv.Value.Background = isMatch ? selectedBrush : (isSupported ? tileBg : tileBgUnsupported);

            if (kv.Value.Child is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is Rectangle rect)
            {
                rect.Stroke = isMatch
                    ? new SolidColorBrush(Color.FromRgb(186, 114, 14))
                    : (isSupported
                        ? new SolidColorBrush(Color.FromRgb(65, 133, 30))
                        : new SolidColorBrush(Color.FromRgb(138, 166, 114)));
                rect.Fill = isMatch
                    ? new SolidColorBrush(Color.FromRgb(255, 252, 235))
                    : new SolidColorBrush(Color.FromRgb(247, 255, 232));
            }
        }
    }

    private void SelectResolution(int width, int height)
    {
        var match = _allModes.FirstOrDefault(m => m.Width == width && m.Height == height);
        if (match is null)
        {
            return;
        }

        _selectedPresetOverride = null;
        _isSuppressingSelection = true;
        try
        {
            ResolutionCombo.SelectedItem = match;
            HighlightSelectedPreset(match);
            _settings.SelectedWidth = match.Width;
            _settings.SelectedHeight = match.Height;
            _settings.Save();
        }
        finally
        {
            _isSuppressingSelection = false;
        }

        UpdateLaunchButtonLabel();
    }

    private void UpdateLaunchButtonLabel()
    {
        var mode = GetActiveTargetMode();
        if (mode is not null)
        {
            if (!mode.IsSupported)
            {
                LaunchButton.Content = $"ℹ  {mode.RatioGroup} ({mode.Width}×{mode.Height}) 해상도 추가 방법 보기";
                return;
            }

            string suffix = mode.IsCurrent ? " (현재 해상도 · 바로 실행)" : "";
            LaunchButton.Content = $"▶  {mode.RatioGroup} ({mode.Width}×{mode.Height})로 게임 실행{suffix}";
        }
        else
        {
            LaunchButton.Content = "선택한 비율로 게임 실행";
        }
    }

    private void ShowCustomResolutionGuide(DisplayModeOption mode)
    {
        string guide =
            $"현재 모니터에 {mode.RatioGroup} ({mode.Width}×{mode.Height}) 해상도가 등록되어 있지 않습니다.\n\n" +
            "아래 방법으로 1회만 등록하면 바로 사용할 수 있습니다:\n" +
            "1. 바탕화면 우클릭 → [NVIDIA 제어판] 열기\n" +
            "2. [디스플레이] → [해상도 변경] → [사용자 정의...]\n" +
            $"3. [사용자 정의 해상도 만들기]에서 가로 {mode.Width}, 세로 {mode.Height}, 주사율 {mode.Frequency}Hz 입력 후 테스트 및 저장\n" +
            "4. 이 런처에서 [새로고침] 버튼 클릭 → 1:1 프리셋이 자동 활성화됩니다.";

        AppendLog($"[안내] {mode.RatioGroup} ({mode.Width}×{mode.Height}) 해상도가 모니터 지원 목록에 없습니다. NVIDIA 제어판에서 사용자 정의 해상도를 추가한 뒤 '새로고침'을 눌러주세요.");
        SetStatus($"{mode.RatioGroup} ({mode.Width}×{mode.Height}) 해상도 등록 필요 (NVIDIA 제어판 → 사용자 정의)", isError: false);
        MessageBox.Show(this, guide, $"{mode.RatioGroup} 사용자 정의 해상도 추가 안내", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ResolutionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingSelection)
        {
            return;
        }

        if (ResolutionCombo.SelectedItem is DisplayModeOption mode)
        {
            _selectedPresetOverride = null;
            HighlightSelectedPreset(mode);
            _settings.SelectedWidth = mode.Width;
            _settings.SelectedHeight = mode.Height;
            _settings.Save();
            UpdateLaunchButtonLabel();
        }
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingSelection)
        {
            return;
        }

        if (MonitorCombo.SelectedItem is MonitorInfo monitor)
        {
            _settings.TargetMonitorDevice = monitor.DeviceName;
            _settings.Save();
            _selectedPresetOverride = null;
            _isSuppressingSelection = true;
            try
            {
                LoadModesForMonitor(monitor);
            }
            finally
            {
                _isSuppressingSelection = false;
            }
            UpdateLaunchButtonLabel();
        }
    }

    private void AdvancedExpander_Expanded(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || WindowState == WindowState.Maximized)
        {
            return;
        }

        double maxAllowed = SystemParameters.WorkArea.Height - 24;
        double desired = Math.Min(ActualHeight + ExpanderExtraHeight, maxAllowed);
        if (desired > ActualHeight)
        {
            _heightAddedByExpander = desired - ActualHeight;
            Height = desired;
        }
    }

    private void AdvancedExpander_Collapsed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || WindowState == WindowState.Maximized || _heightAddedByExpander <= 0)
        {
            return;
        }

        Height = Math.Max(MinHeight, ActualHeight - _heightAddedByExpander);
        _heightAddedByExpander = 0;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isLaunching)
        {
            return;
        }

        LoadMonitorsAndModes();
        AppendLog("모니터 및 지원 해상도 목록을 새로고침했습니다.");
    }

    private void ResetUriButton_Click(object sender, RoutedEventArgs e)
    {
        UriTextBox.Text = "googleplaygames://launch/?id=com.epidgames.trickcalrevive";
        SaveAdvancedSettingsFromUi();
    }

    private void SettingsField_Changed(object sender, RoutedEventArgs e)
    {
        SaveAdvancedSettingsFromUi();
    }

    private void SaveAdvancedSettingsFromUi()
    {
        string uri = UriTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(uri))
        {
            _settings.LaunchUri = uri;
        }

        if (double.TryParse(RestoreDelayBox.Text, out double delay))
        {
            _settings.RestoreDelaySeconds = LauncherSettings.Clamp(delay, 0.5, 15.0);
        }
        RestoreDelayBox.Text = _settings.RestoreDelaySeconds.ToString("0.0");

        if (int.TryParse(TimeoutBox.Text, out int timeout))
        {
            _settings.TimeoutSeconds = LauncherSettings.Clamp(timeout, 10, 180);
        }
        TimeoutBox.Text = _settings.TimeoutSeconds.ToString();

        _settings.Save();
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        await StartLaunchAsync();
    }

    private async Task StartLaunchAsync()
    {
        if (_isLaunching)
        {
            return;
        }

        SaveAdvancedSettingsFromUi();

        if (MonitorCombo.SelectedItem is not MonitorInfo monitor)
        {
            SetStatus("오류: 선택된 모니터가 없습니다.", isError: true);
            return;
        }

        var targetMode = GetActiveTargetMode();
        if (targetMode is null)
        {
            SetStatus("오류: 실행할 해상도를 선택해 주세요.", isError: true);
            return;
        }

        if (!targetMode.IsSupported)
        {
            ShowCustomResolutionGuide(targetMode);
            return;
        }

        string uri = _settings.LaunchUri.Trim();
        if (string.IsNullOrWhiteSpace(uri))
        {
            SetStatus("오류: 실행 바로가기 URI가 비어 있습니다.", isError: true);
            return;
        }

        SetBusyState(true);
        _launchCts = new CancellationTokenSource();
        AppendLog($"────────── 실행 시작: {targetMode.RatioGroup} ({targetMode.Width}×{targetMode.Height}) ──────────");

        try
        {
            var result = await _launcherService.LaunchWithResolutionAsync(
                monitor.DeviceName,
                targetMode,
                uri,
                _settings.RestoreDelaySeconds,
                _settings.TimeoutSeconds,
                msg => Dispatcher.Invoke(() => AppendLog(msg)),
                status => Dispatcher.Invoke(() => SetStatus(status, isRunning: true)),
                _launchCts.Token);

            SetStatus(result.Summary, isError: !result.Success);
        }
        catch (Exception ex)
        {
            DisplayManager.RestoreEmergencyIfNeeded();
            AppendLog($"[예외] {ex.Message}");
            SetStatus($"실행 중 오류 발생: {ex.Message}", isError: true);
        }
        finally
        {
            _launchCts?.Dispose();
            _launchCts = null;
            SetBusyState(false);
            LoadMonitorsAndModes();
        }
    }

    private void RestoreCancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_launchCts is not null && !_launchCts.IsCancellationRequested)
        {
            AppendLog("취소 및 즉시 해상도 복구를 요청했습니다...");
            _launchCts.Cancel();
        }
        else if (DisplayManager.HasPendingRestore)
        {
            var r = DisplayManager.RestoreOriginalResolution();
            AppendLog(r.Message);
            SetStatus(r.Message, isError: !r.Success);
        }
    }

    private void SetBusyState(bool busy)
    {
        _isLaunching = busy;
        LaunchButton.IsEnabled = !busy;
        ResolutionCombo.IsEnabled = !busy;
        MonitorCombo.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy;
        UriTextBox.IsEnabled = !busy;
        RestoreDelayBox.IsEnabled = !busy;
        TimeoutBox.IsEnabled = !busy;
        RestoreCancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string text, bool isRunning = false, bool isError = false)
    {
        StatusText.Text = text;
        if (isError)
        {
            StatusDot.Fill = (Brush)FindResource("DangerBrush");
        }
        else if (isRunning)
        {
            StatusDot.Fill = (Brush)FindResource("AccentBrush");
        }
        else
        {
            StatusDot.Fill = (Brush)FindResource("SuccessBrush");
        }
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (LogTextBox.Text.Length > 0)
        {
            LogTextBox.AppendText(Environment.NewLine);
        }
        LogTextBox.AppendText(line);
        LogTextBox.ScrollToEnd();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_launchCts is not null && !_launchCts.IsCancellationRequested)
        {
            _launchCts.Cancel();
        }
        DisplayManager.RestoreEmergencyIfNeeded();
    }
}
