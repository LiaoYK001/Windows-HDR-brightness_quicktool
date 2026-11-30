using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace HdrBrightness;

public partial class MainWindow : Window
{
    private const string HotkeyHelp = "Ctrl+Alt+B 打开 · Ctrl+Alt+PageUp / PageDown 调节";
    private const int DisplayChangeMessage = 0x007E;
    private const int HotkeyMessage = 0x0312;
    private const int OpenPanelId = 1;
    private const int IncreaseId = 2;
    private const int DecreaseId = 3;
    private const uint ControlAltNoRepeat = 0x4003;
    private const int BrightnessStep = 5;

    private readonly Forms.NotifyIcon trayIcon;
    private readonly Drawing.Icon appIcon;
    private readonly Forms.ContextMenuStrip trayMenu;
    private readonly IntPtr hwnd;
    private readonly DispatcherTimer writeDelay;
    private readonly DispatcherTimer displayChangeDelay;
    private Preferences preferences = Preferences.Load();
    private (HdrDisplay Display, int Percent)? pendingWrite;
    private bool updatingUi = true;
    private bool exiting;

    public MainWindow()
    {
        InitializeComponent();

        writeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        writeDelay.Tick += (_, _) => ApplyPending();
        displayChangeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        displayChangeDelay.Tick += (_, _) =>
        {
            displayChangeDelay.Stop();
            if (IsVisible)
                RefreshDisplays();
        };

        hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd).AddHook(HandleMessage);
        appIcon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
        trayMenu = new Forms.ContextMenuStrip();
        trayMenu.Items.Add("打开亮度面板", null, (_, _) => OpenPanel());
        trayMenu.Items.Add("退出", null, (_, _) => ExitApp());
        trayIcon = new Forms.NotifyIcon { Icon = appIcon, Text = Title, ContextMenuStrip = trayMenu, Visible = true };
        trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                OpenPanel();
        };

        if (preferences.HotkeysEnabled)
            ConfigureHotkeys(true);
        updatingUi = false;
    }

    internal void OpenPanel()
    {
        if (exiting)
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
        if (!exiting)
        {
            e.Cancel = true;
            ApplyPending();
            Hide();
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        writeDelay.Stop();
        displayChangeDelay.Stop();
        UnregisterHotkeys();
        trayIcon.Dispose();
        trayMenu.Dispose();
        appIcon.Dispose();
        base.OnClosed(e);
    }

    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshDisplays();
    private void ExitClicked(object sender, RoutedEventArgs e) => ExitApp();
    private void DimClicked(object sender, RoutedEventArgs e) => Adjust(-BrightnessStep);
    private void BrightenClicked(object sender, RoutedEventArgs e) => Adjust(BrightnessStep);
    private void HotkeysClicked(object sender, RoutedEventArgs e) => ConfigureHotkeys(HotkeysToggle.IsChecked == true);

    private void RefreshDisplays()
    {
        ApplyPending();
        var previous = Displays.SelectedItem as HdrDisplay;
        string? error = null;
        updatingUi = true;
        try
        {
            var displays = DisplayController.GetDisplays();
            string? preferred = preferences.MonitorDevicePath;
            var selected =
                (preferred is null ? null : displays.Find(display =>
                    string.Equals(display.DevicePath, preferred, StringComparison.OrdinalIgnoreCase)))
                ?? (previous is null ? null : displays.Find(display => display.Target == previous.Target &&
                    string.Equals(display.DevicePath, previous.DevicePath, StringComparison.OrdinalIgnoreCase)))
                ?? displays.FirstOrDefault(display => display.HdrActive)
                ?? displays.FirstOrDefault();

            Displays.ItemsSource = displays;
            Displays.SelectedItem = selected;
            Displays.IsEnabled = displays.Count > 1;
        }
        catch (Win32Exception ex)
        {
            Displays.ItemsSource = null;
            Displays.IsEnabled = false;
            error = $"无法检测显示器（Windows 错误 {ex.NativeErrorCode}）。请刷新后重试。";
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
        if (Displays.SelectedItem is HdrDisplay display)
            SavePreferences(preferences with { MonitorDevicePath = display.DevicePath });
        SyncBrightness();
    }

    private void SyncBrightness(string? error = null)
    {
        int? percent = null;
        string status;
        switch (Displays.SelectedItem)
        {
            case HdrDisplay { HdrActive: true } display:
                try
                {
                    percent = DisplayController.ReadBrightness(display);
                    status = FormatWhiteLevel(percent.Value);
                }
                catch (Win32Exception ex)
                {
                    status = $"无法读取白电平（Windows 错误 {ex.NativeErrorCode}）。";
                }
                break;
            case HdrDisplay:
                status = "请先在 Windows 显示设置中为这块屏幕开启 HDR。";
                break;
            default:
                status = "未检测到支持 HDR 的活动显示器。";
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
        if (updatingUi || Displays.SelectedItem is not HdrDisplay { HdrActive: true } display)
            return;

        int percent = (int)Math.Round(e.NewValue);
        pendingWrite = (display, percent);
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
            error = $"无法应用亮度（Windows 错误 {ex.NativeErrorCode}）。请检查 HDR 状态后重试。";
        }
        SyncBrightness(error);
    }

    private static string FormatWhiteLevel(int percent) => $"参考白电平 {DisplayController.ToNits(percent)} 尼特";

    private void ConfigureHotkeys(bool enabled)
    {
        UnregisterHotkeys();
        if (enabled && !(RegisterHotKey(hwnd, OpenPanelId, ControlAltNoRepeat, 0x42) &&
                         RegisterHotKey(hwnd, IncreaseId, ControlAltNoRepeat, 0x21) &&
                         RegisterHotKey(hwnd, DecreaseId, ControlAltNoRepeat, 0x22)))
        {
            int error = Marshal.GetLastWin32Error();
            UnregisterHotkeys();
            HotkeysToggle.IsChecked = false;
            HotkeyHint.Text = $"无法注册全局快捷键（Windows 错误 {error}）。";
            SavePreferences(preferences with { HotkeysEnabled = false });
            return;
        }

        HotkeysToggle.IsChecked = enabled;
        HotkeyHint.Text = HotkeyHelp;
        SavePreferences(preferences with { HotkeysEnabled = enabled });
    }

    private void UnregisterHotkeys()
    {
        UnregisterHotKey(hwnd, OpenPanelId);
        UnregisterHotKey(hwnd, IncreaseId);
        UnregisterHotKey(hwnd, DecreaseId);
    }

    private void SavePreferences(Preferences newPreferences)
    {
        if (preferences == newPreferences)
            return;
        preferences = newPreferences;
        if (!preferences.TrySave())
            HotkeyHint.Text = "无法保存偏好，本次运行仍可使用当前设置。";
    }

    private IntPtr HandleMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == DisplayChangeMessage)
        {
            displayChangeDelay.Stop();
            displayChangeDelay.Start();
        }
        if (message == HotkeyMessage && HotkeysToggle.IsChecked == true)
        {
            handled = true;
            int id = wParam.ToInt32();
            if (id == OpenPanelId)
                OpenPanel();
            else if (id is IncreaseId or DecreaseId)
            {
                RefreshDisplays();
                Adjust(id == IncreaseId ? BrightnessStep : -BrightnessStep);
            }
        }
        return IntPtr.Zero;
    }

    private void ExitApp()
    {
        ApplyPending();
        exiting = true;
        UnregisterHotkeys();
        Application.Current.Shutdown();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
