using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RandomPicker.Services;
using RandomPicker.ViewModels;

namespace RandomPicker.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private PixelPoint _savedPosition;
    private double _savedWidth = 1080;
    private double _savedHeight = 740;
    private WindowState _savedWindowState = WindowState.Normal;
    private bool _hasSavedBounds;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _viewModel.DrawRequested += OnDrawRequested;
        _viewModel.ResultApplied += OnResultApplied;
        _viewModel.ThemeChanged += OnThemeChanged;
        _viewModel.TabChanged += OnTabChanged;
        _viewModel.SidebarModeChanged += OnSidebarModeChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        TitleBar.PointerPressed += OnTitleBarPointerPressed;
        SidebarTitleBar.PointerPressed += OnTitleBarPointerPressed;
        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaxButton.Click += (_, _) => ToggleMaximize();
        CloseButton.Click += (_, _) => Close();
        SidebarCloseButton.Click += (_, _) => Close();

        AboutBackdrop.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && (v == AboutCard || v.FindAncestorOfType<Border>() == AboutCard))
                return;
            _viewModel.IsAboutOpen = false;
        };

        OpenGithubButton.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com/Luo-Jacob") { UseShellExecute = true });
            }
            catch
            {
                _viewModel.Status = "GitHub 主页：https://github.com/Luo-Jacob";
            }
        };

        NewStudentBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _viewModel.AddStudentCommand.Execute(null);
                e.Handled = true;
            }
        };

        KeyDown += OnWindowKeyDown;

        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty)
                UpdateMaximizedPadding();
        };

        Loaded += (_, _) =>
        {
            UpdateMaximizedPadding();
            _ = AnimationHelper.TransformAsync(StageCard, new TransformState(0.985, 0, 0, 8), AnimationHelper.Identity, 240, Ease.CubicOut);
        };
    }

    private void UpdateMaximizedPadding()
    {
        RootContainer.Padding = WindowState == WindowState.Maximized
            ? OffScreenMargin
            : new Thickness(0);
    }

    private void OnSidebarModeChanged(bool sidebar)
    {
        if (sidebar)
        {
            _savedWindowState = WindowState;
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;

            _savedPosition = Position;
            _savedWidth = Bounds.Width > 300 ? Bounds.Width : 1080;
            _savedHeight = Bounds.Height > 300 ? Bounds.Height : 740;
            _hasSavedBounds = true;

            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            MinWidth = 160;
            MinHeight = 500;
            Width = 176;

            if (screen is not null)
            {
                double scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
                var area = screen.WorkingArea;
                double workH = area.Height / scale;
                Height = Math.Max(520, Math.Min(740, workH - 36));
                int pxW = (int)Math.Round(Width * scale);
                int pxH = (int)Math.Round(Height * scale);
                int x = Math.Max(area.X, area.Right - pxW - (int)Math.Round(8 * scale));
                int y = area.Y + Math.Max(0, (area.Height - pxH) / 2);
                Position = new PixelPoint(x, y);
            }
            else
            {
                Height = 700;
            }
        }
        else
        {
            MinWidth = 920;
            MinHeight = 640;
            if (_hasSavedBounds)
            {
                Width = Math.Max(MinWidth, _savedWidth);
                Height = Math.Max(MinHeight, _savedHeight);
                Position = _savedPosition;
                if (_savedWindowState == WindowState.Maximized)
                    WindowState = WindowState.Maximized;
            }
            else
            {
                Width = 1080;
                Height = 740;
            }
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.IsAboutOpen)
        {
            _viewModel.IsAboutOpen = false;
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Space || (!_viewModel.IsDrawTab && !_viewModel.IsSidebarMode)) return;
        if (_viewModel.IsAboutOpen) return;
        if (FocusManager?.GetFocusedElement() is TextBox) return;

        if (_viewModel.StartDrawCommand.CanExecute(null))
        {
            _viewModel.StartDrawCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        if (e.Source is Visual source &&
            (source.FindAncestorOfType<Button>() is not null ||
             source.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>() is not null))
            return;

        if (e.ClickCount == 2 && !_viewModel.IsSidebarMode)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private async void OnDrawRequested(DrawOutcome outcome)
    {
        try
        {
            if (_viewModel.Instant)
            {
                _viewModel.ApplyResult();
                return;
            }

            DrawOutcome? current = outcome;
            while (current is not null)
            {
                var overlay = new DrawOverlayWindow(
                    current.Ids,
                    _viewModel.Students.Select(x => x.Id).ToList(),
                    _viewModel.DurationMs,
                    _viewModel.HoldOverlay,
                    _viewModel.SoundEnabled,
                    _viewModel.SpeechEnabled);
                await overlay.ShowDialog(this);
                _viewModel.ApplyResult();

                if (!overlay.DrawAgainRequested) break;
                current = _viewModel.PrepareNextDraw();
            }
        }
        catch
        {
            _viewModel.CancelDraw();
        }
    }

    private async void OnResultApplied()
    {
        if (_viewModel.IsSidebarMode) return;
        _ = AnimationHelper.ScaleAsync(StageCard, 1.008, 1, 240);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);

        var chips = ResultItems.GetVisualDescendants()
            .OfType<Border>()
            .Where(b => b.Classes.Contains("resultChip"))
            .ToList();

        for (int i = 0; i < chips.Count; i++)
        {
            chips[i].Opacity = 0;
            _ = AnimationHelper.PopAsync(chips[i], 0.78, 360);
            _ = AnimationHelper.OpacityAsync(chips[i], 0, 1, 180);
            await Task.Delay(45);
        }
    }

    private async void OnThemeChanged(string theme)
    {
        Control target = _viewModel.ActiveTab switch
        {
            1 => PoolTab,
            2 => ScriptTab,
            _ => DrawTab
        };
        await AnimationHelper.OpacityAsync(target, 0.65, 1, 180);
    }

    private void OnTabChanged(int tabIndex)
    {
        Control target = tabIndex switch
        {
            1 => PoolTab,
            2 => ScriptTab,
            _ => DrawTab
        };
        _ = AnimationHelper.FadeSlideInAsync(target, 8, 180);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CountText))
            _ = AnimationHelper.ScaleAsync(CountValue, 1.22, 1, 200);
    }

    public void SelectTab(string tab) => _viewModel.SelectTab(tab);
    public void SetTheme(string theme) => _viewModel.SetTheme(theme);
    public void SetInstant(bool instant) => _viewModel.Instant = instant;
    public void SetSidebarMode(bool sidebar) => _viewModel.SetSidebarMode(sidebar);
    public void OpenAbout() => _viewModel.IsAboutOpen = true;
    public void StartDebugDraw() => _viewModel.StartDrawCommand.Execute(null);

    public Task SaveScreenshotAsync(string path)
    {
        var width = Math.Max(1, (int)Bounds.Width);
        var height = Math.Max(1, (int)Bounds.Height);
        var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(this);
        bitmap.Save(path);

        var json = $$"""
            {
              "IsExtendedIntoWindowDecorations": {{(IsExtendedIntoWindowDecorations ? "true" : "false")}},
              "ExtendClientAreaChromeHints": "{{ExtendClientAreaChromeHints}}",
              "WindowDecorationMargin": "{{WindowDecorationMargin}}",
              "Bounds": "{{Bounds}}",
              "ClientSize": "{{ClientSize}}"
            }
            """;
        File.WriteAllText(System.IO.Path.ChangeExtension(path, ".json"), json);

        return Task.CompletedTask;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.FlushSave();
        base.OnClosed(e);
    }
}
