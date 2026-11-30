using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;

namespace HdrBrightness;

public partial class MainWindow : Window
{
    private const int DisplayChangeMessage = 0x007E;
    private const int BrightnessStep = 5;

    private readonly nint tray;
    private readonly DispatcherTimer writeDelay;
    private readonly DispatcherTimer displayChangeDelay;
    private Preferences preferences = Preferences.Load();
    private (HdrDisplay Display, int Percent)? pendingWrite;
    private nint hwnd;
    private int hotkeyError;
    private bool startupError;
    private bool settingsError;
    private bool updatingUi = true;
    private bool closing;

    internal MainWindow(nint tray)
    {
        this.tray = tray;
        InitializeComponent();

        writeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        writeDelay.Tick += (_, _) => ApplyPending();
        displayChangeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        displayChangeDelay.Tick += (_, _) =>
        {
            displayChangeDelay.Stop();
            RefreshDisplays();
        };

        hotkeyError = TrayMessages.Send(tray, TrayMessages.GetHotkeyError);
        HotkeysToggle.IsChecked = preferences.HotkeysEnabled && hotkeyError == 0;
        startupError = !StartupRegistration.TryRead(out bool startup);
        StartupToggle.IsChecked = startup;
        ApplyLanguage();
    }

    internal bool RegisterWithTray()
    {
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd).AddHook(HandleMessage);
        return TrayMessages.Send(tray, TrayMessages.PanelReady, hwnd) == 0;
    }

    internal void OpenPanel()
    {
        if (closing)
            return;
        RefreshDisplays();
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        RefreshDisplays();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        closing = true;
        ApplyPending();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        writeDelay.Stop();
        displayChangeDelay.Stop();
        TrayMessages.PostMessageW(tray, TrayMessages.PanelClosed, hwnd);
        base.OnClosed(e);
    }

    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshDisplays();

    private void ExitClicked(object sender, RoutedEventArgs e)
    {
        TrayMessages.PostMessageW(tray, TrayMessages.Quit);
        Close();
    }

    private void DimClicked(object sender, RoutedEventArgs e) => Adjust(-BrightnessStep);
    private void BrightenClicked(object sender, RoutedEventArgs e) => Adjust(BrightnessStep);

    private void HotkeysClicked(object sender, RoutedEventArgs e)
    {
        bool enabled = HotkeysToggle.IsChecked == true;
        hotkeyError = TrayMessages.Send(tray, TrayMessages.SetHotkeys, enabled ? 1 : 0);
        if (hotkeyError != 0)
            HotkeysToggle.IsChecked = false;
        else if (!SavePreferences(preferences with { HotkeysEnabled = enabled }))
        {
            HotkeysToggle.IsChecked = preferences.HotkeysEnabled;
            hotkeyError = TrayMessages.Send(tray, TrayMessages.SetHotkeys, preferences.HotkeysEnabled ? 1 : 0);
            if (hotkeyError != 0)
                HotkeysToggle.IsChecked = false;
        }
        UpdateSettingsText();
    }

    private void StartupClicked(object sender, RoutedEventArgs e)
    {
        bool enabled = StartupToggle.IsChecked == true;
        startupError = !StartupRegistration.TrySet(enabled);
        if (startupError)
            StartupToggle.IsChecked = StartupRegistration.TryRead(out bool actual) ? actual : !enabled;
        UpdateSettingsText();
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingUi)
            return;

        if (SavePreferences(preferences with { Language = InterfaceLanguage.SelectedIndex == 1 ? "en" : "zh-CN" }))
            TrayMessages.PostMessageW(tray, TrayMessages.UpdateLanguage);
        ApplyLanguage();
        RefreshDisplays();
    }

    private bool SavePreferences(Preferences next)
    {
        if (preferences == next)
            return true;
        settingsError = !next.TrySave();
        if (!settingsError)
            preferences = next;
        UpdateSettingsText();
        return !settingsError;
    }

    private string Text(string chinese, string english) => preferences.IsEnglish ? english : chinese;

    private void ApplyLanguage()
    {
        updatingUi = true;
        Language = XmlLanguage.GetLanguage(Text("zh-CN", "en-US"));
        InterfaceLanguage.SelectedIndex = preferences.IsEnglish ? 1 : 0;
        Title = TrayMessages.Title(preferences.IsEnglish);
        Heading.Text = Text("SDR 内容亮度", "SDR content brightness");
        DisplayLabel.Text = Text("HDR 显示器", "HDR display");
        WhiteLevelLabel.Text = Text("白电平", "White level");
        RefreshButton.Content = Text("刷新", "Refresh");
        AutomationProperties.SetName(RefreshButton, Text("刷新 HDR 显示器", "Refresh HDR displays"));
        AutomationProperties.SetName(DimButton, Text("降低亮度 5 个百分点", "Decrease brightness by 5 percentage points"));
        AutomationProperties.SetName(BrightenButton, Text("提高亮度 5 个百分点", "Increase brightness by 5 percentage points"));
        AutomationProperties.SetName(BrightnessSlider, Text("SDR 内容亮度百分比", "SDR content brightness percentage"));
        HotkeysToggle.Content = Text("启用全局快捷键", "Enable global hotkeys");
        StartupToggle.Content = Text("随 Windows 登录启动", "Start at Windows sign-in");
        LanguageLabel.Text = Text("界面语言", "Language");
        ExitButton.Content = TrayMessages.ExitLabel(preferences.IsEnglish);
        TrayHint.Text = Text("关闭窗口后可从系统托盘打开", "Reopen the panel from the system tray");
        UpdateSettingsText();
        updatingUi = false;
    }

    private void UpdateSettingsText()
    {
        HotkeyHint.Text = hotkeyError == 0
            ? Text("Ctrl+Alt+B 打开 · Ctrl+Alt+PageUp / PageDown 调节",
                   "Ctrl+Alt+B to open · Ctrl+Alt+PageUp / PageDown to adjust")
            : Text($"无法注册全局快捷键（Windows 错误 {hotkeyError}）。",
                   $"Could not register global hotkeys (Windows error {hotkeyError}).");
        StartupHint.Text = startupError
            ? Text("无法读取或更改登录启动设置。", "Could not read or change the startup setting.")
            : Text("登录后直接进入系统托盘。", "Starts in the system tray when you sign in.");
        SettingsStatus.Text = Text("无法保存偏好。", "Could not save preferences.");
        SettingsStatus.Visibility = settingsError ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDisplays()
    {
        ApplyPending();
        var previous = (Displays.SelectedItem as DisplayOption)?.Display;
        string? error = null;
        updatingUi = true;
        try
        {
            var displays = DisplayController.GetDisplays();
            var selected = DisplayController.SelectDisplay(displays, preferences.MonitorDevicePath, previous);
            var options = displays.Select(display => new DisplayOption(display,
                display.HdrActive ? display.Name : display.Name + Text("（HDR 未开启）", " (HDR off)"))).ToList();
            Displays.ItemsSource = options;
            Displays.SelectedItem = options.Find(option => option.Display == selected);
            Displays.IsEnabled = options.Count > 1;
        }
        catch (Win32Exception ex)
        {
            Displays.ItemsSource = null;
            Displays.IsEnabled = false;
            error = Text($"无法检测显示器（Windows 错误 {ex.NativeErrorCode}）。请刷新后重试。",
                         $"Could not detect displays (Windows error {ex.NativeErrorCode}). Try refreshing.");
        }
        finally
        {
            updatingUi = false;
        }
        SyncBrightness(error);
    }

    private void DisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingUi)
            return;

        ApplyPending();
        if (Displays.SelectedItem is DisplayOption option)
            SavePreferences(preferences with { MonitorDevicePath = option.Display.DevicePath });
        SyncBrightness();
    }

    private void SyncBrightness(string? error = null)
    {
        int? percent = null;
        string status;
        switch ((Displays.SelectedItem as DisplayOption)?.Display)
        {
            case HdrDisplay { HdrActive: true } display:
                try
                {
                    percent = DisplayController.ReadBrightness(display);
                    status = FormatWhiteLevel(percent.Value);
                }
                catch (Win32Exception ex)
                {
                    status = Text($"无法读取白电平（Windows 错误 {ex.NativeErrorCode}）。",
                                  $"Could not read the white level (Windows error {ex.NativeErrorCode}).");
                }
                break;
            case HdrDisplay:
                status = Text("请先在 Windows 显示设置中为这块屏幕开启 HDR。",
                              "Turn on HDR for this display in Windows Settings.");
                break;
            default:
                status = Text("未检测到支持 HDR 的活动显示器。", "No active HDR-capable displays were found.");
                break;
        }

        updatingUi = true;
        BrightnessSlider.IsEnabled = DimButton.IsEnabled = BrightenButton.IsEnabled = percent.HasValue;
        BrightnessSlider.Value = percent ?? 0;
        BrightnessValue.Text = percent is int value ? $"{value}%" : "—";
        DisplayStatus.Text = error ?? status;
        updatingUi = false;
    }

    private void BrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingUi || Displays.SelectedItem is not DisplayOption { Display.HdrActive: true } option)
            return;

        int percent = (int)Math.Round(e.NewValue);
        pendingWrite = (option.Display, percent);
        BrightnessValue.Text = $"{percent}%";
        DisplayStatus.Text = FormatWhiteLevel(percent);
        writeDelay.Stop();
        writeDelay.Start();
    }

    private void Adjust(int delta)
    {
        if (BrightnessSlider.IsEnabled)
        {
            BrightnessSlider.Value = Math.Clamp(BrightnessSlider.Value + delta, 0, 100);
            ApplyPending();
        }
    }

    private void ApplyPending()
    {
        writeDelay.Stop();
        if (pendingWrite is not { } change)
            return;

        pendingWrite = null;
        string? error = null;
        try
        {
            DisplayController.WriteBrightness(change.Display, change.Percent);
        }
        catch (Win32Exception ex)
        {
            error = Text($"无法应用亮度（Windows 错误 {ex.NativeErrorCode}）。请检查 HDR 状态后重试。",
                         $"Could not apply brightness (Windows error {ex.NativeErrorCode}). Check HDR and try again.");
        }
        SyncBrightness(error);
    }

    private string FormatWhiteLevel(int percent) => Text($"参考白电平 {DisplayController.ToNits(percent)} 尼特",
        $"Reference white level {DisplayController.ToNits(percent)} nits");

    private nint HandleMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case DisplayChangeMessage:
                displayChangeDelay.Stop();
                displayChangeDelay.Start();
                break;
            case (int)TrayMessages.OpenPanel:
                Dispatcher.BeginInvoke(OpenPanel);
                break;
            case (int)TrayMessages.AdjustBrightness:
                RefreshDisplays();
                Adjust((int)wParam);
                break;
            case (int)TrayMessages.Quit:
                Dispatcher.BeginInvoke(Close);
                break;
            default:
                return 0;
        }
        handled = message != DisplayChangeMessage;
        return 0;
    }

    private sealed record DisplayOption(HdrDisplay Display, string Label);
}
