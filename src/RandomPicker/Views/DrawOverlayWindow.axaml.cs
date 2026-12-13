using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RandomPicker.Services;

namespace RandomPicker.Views;

/// <summary>全屏抽取：每个学号一个滚轮，速度按 ease-out 逐渐衰减，轮到自己时定格并爆粒子。</summary>
public partial class DrawOverlayWindow : Window
{
    private sealed class Reel
    {
        public Border Host = null!;
        public Border Glow = null!;
        public StackPanel Strip = null!;
        public TranslateTransform StripTranslate = null!;
        public Border[] Slots = [];
        public TextBlock[] Labels = [];
        public string[] Sequence = [];
        public double ItemHeight;
        public double Distance;
        public double Duration;
        public double Width;
        public double Height;
        public int Index = -1;
        public bool Landed;
    }

    private sealed class Particle
    {
        public Control Visual = null!;
        public RotateTransform Rotate = null!;
        public TranslateTransform Translate = null!;
        public double X, Y, VX, VY, Life, MaxLife, Rotation, Spin;
    }

    private readonly IReadOnlyList<string> _ids;
    private readonly IReadOnlyList<string> _pool;
    private readonly int _durationMs;
    private readonly bool _holdOverlay;
    private readonly bool _soundEnabled;
    private readonly bool _speechEnabled;
    private readonly List<Reel> _reels = [];
    private readonly List<Particle> _particles = [];
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _stopwatch = new();
    private double _lastElapsed;
    private bool _allRevealed;
    private bool _closing;

    public bool DrawAgainRequested { get; private set; }

    public DrawOverlayWindow()
    {
        InitializeComponent();
        _ids = [];
        _pool = [];
        _durationMs = 4000;
        _timer = new DispatcherTimer();
    }

    public DrawOverlayWindow(
        IReadOnlyList<string> ids,
        IReadOnlyList<string> pool,
        int durationMs,
        bool holdOverlay = true,
        bool soundEnabled = true,
        bool speechEnabled = false)
    {
        InitializeComponent();
        _ids = ids;
        _pool = pool.Count > 0 ? pool : ids.Count > 0 ? ids : ["A1"];
        _durationMs = Math.Clamp(durationMs, 3000, 5000);
        _holdOverlay = holdOverlay;
        _soundEnabled = soundEnabled;
        _speechEnabled = speechEnabled;

        BuildReels();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;
        Loaded += OnLoaded;
        DrawAgainButton.Click += (_, _) =>
        {
            if (_closing) return;
            DrawAgainRequested = true;
            _ = CloseAfterAsync(0);
        };
        ReturnButton.Click += (_, _) =>
        {
            if (_closing) return;
            _ = CloseAfterAsync(0);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Space) HandleAction();
        };
        PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>() is not null) return;
            HandleAction();
        };
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _stopwatch.Start();
        _timer.Start();

        var args = Environment.GetCommandLineArgs();
        var single = args.FirstOrDefault(a => a.StartsWith("--overlay-screenshot=", StringComparison.Ordinal));
        if (single is not null)
        {
            string path = single["--overlay-screenshot=".Length..];
            _ = CaptureFramesAsync([0.35 * _durationMs], path, appendIndex: false);
        }

        var frames = args.FirstOrDefault(a => a.StartsWith("--overlay-frames=", StringComparison.Ordinal));
        if (frames is not null)
        {
            string dir = frames["--overlay-frames=".Length..];
            double[] ratios = [0.06, 0.2, 0.4, 0.6, 0.8, 0.93, 1.0, 1.12];
            double[] times = ratios.Select(r => r * _durationMs).ToArray();
            _ = CaptureFramesAsync(times, dir, appendIndex: true);
        }

        if (args.Contains("--overlay-reveal"))
        {
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await Task.Delay(350);
                HandleAction();
                var revArg = args.FirstOrDefault(a => a.StartsWith("--overlay-reveal-shot=", StringComparison.Ordinal));
                if (revArg is not null)
                {
                    await Task.Delay(350);
                    string path = revArg["--overlay-reveal-shot=".Length..];
                    if (Bounds.Width >= 1 && Bounds.Height >= 1)
                    {
                        var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                        bitmap.Render(this);
                        bitmap.Save(path);
                    }
                }
            });
        }
    }

    private async Task CaptureFramesAsync(double[] timesMs, string target, bool appendIndex)
    {
        foreach (double time in timesMs)
        {
            while (_stopwatch.Elapsed.TotalMilliseconds < time && !_closing)
                await Task.Delay(20);

            if (_closing) return;

            string path = appendIndex
                ? System.IO.Path.Combine(target, $"frame_{time:0000}.png")
                : target;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (Bounds.Width < 1 || Bounds.Height < 1) return;
                var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                bitmap.Render(this);
                bitmap.Save(path);
            });
        }
    }

    private static Brush ResourceBrush(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Brush brush
            ? brush
            : new SolidColorBrush(Colors.Transparent);

    private static Brush ParticleBrush(int index)
    {
        string key = (index % 3) switch { 0 => "C_Accent", 1 => "C_Accent2", _ => "C_Accent3" };
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color)
            return new SolidColorBrush(color);
        return new SolidColorBrush(Colors.White);
    }

    private void BuildReels()
    {
        int count = _ids.Count;
        (double width, double itemHeight, double fontSize) = count switch
        {
            1 => (420, 190, 140),
            2 => (376, 172, 124),
            3 => (332, 150, 106),
            4 => (294, 138, 92),
            <= 6 => (248, 116, 76),
            <= 8 => (216, 100, 62),
            _ => (186, 86, 52)
        };
        double viewport = itemHeight * 1.6;

        for (int i = 0; i < count; i++)
        {
            double duration = count == 1
                ? _durationMs
                : _durationMs * (0.55 + 0.45 * i / (count - 1));

            int steps = Math.Max(14, (int)Math.Round(duration / 1000.0 * 7.5) + Random.Shared.Next(0, 4));
            var sequence = new string[steps + 1];
            string? previous = null;
            for (int s = 0; s < steps; s++)
            {
                sequence[s] = NextIdle(previous, _ids[i]);
                previous = sequence[s];
            }
            sequence[steps] = _ids[i];

            var slots = new Border[3];
            var labels = new TextBlock[3];
            for (int k = 0; k < 3; k++)
            {
                labels[k] = new TextBlock
                {
                    Text = sequence[Math.Clamp(k - 1, 0, steps)],
                    FontSize = fontSize,
                    FontWeight = FontWeight.Bold,
                    Foreground = ResourceBrush("TextBrush"),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                slots[k] = new Border
                {
                    Height = itemHeight,
                    Padding = new Thickness(14, 4),
                    Child = new Viewbox
                    {
                        Stretch = Stretch.Uniform,
                        StretchDirection = StretchDirection.DownOnly,
                        Child = labels[k]
                    }
                };
            }

            var stripTranslate = new TranslateTransform(0, -0.7 * itemHeight);
            var strip = new StackPanel
            {
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                RenderTransform = stripTranslate,
                Children = { slots[0], slots[1], slots[2] }
            };

            var glow = new Border
            {
                Background = ResourceBrush("Aurora1"),
                Opacity = 0,
                IsHitTestVisible = false
            };

            var host = new Border
            {
                Width = width,
                Height = viewport,
                CornerRadius = new CornerRadius(22),
                Background = ResourceBrush("SurfaceBrush"),
                BorderBrush = ResourceBrush("BorderBrushKey"),
                BorderThickness = new Thickness(2),
                ClipToBounds = true,
                Margin = new Thickness(9),
                Child = new Grid { Children = { glow, strip } }
            };

            ReelHost.Children.Add(host);

            _reels.Add(new Reel
            {
                Host = host,
                Glow = glow,
                Strip = strip,
                StripTranslate = stripTranslate,
                Slots = slots,
                Labels = labels,
                Sequence = sequence,
                ItemHeight = itemHeight,
                Distance = steps * itemHeight,
                Duration = duration,
                Width = width,
                Height = viewport
            });
        }
    }

    private string NextIdle(string? previous, string target)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string candidate = _pool[Random.Shared.Next(_pool.Count)];
            if (candidate != previous && candidate != target) return candidate;
        }
        return _pool[Random.Shared.Next(_pool.Count)];
    }

    private void Tick(object? sender, EventArgs e)
    {
        double elapsed = _stopwatch.Elapsed.TotalMilliseconds;
        double dt = Math.Min(60, elapsed - _lastElapsed);
        _lastElapsed = elapsed;

        if (!_closing && !_allRevealed)
        {
            bool allLanded = true;
            foreach (var reel in _reels)
            {
                if (reel.Landed) continue;
                if (!UpdateReel(reel, elapsed)) allLanded = false;
            }

            if (allLanded)
            {
                OnAllRevealed();
            }
        }

        if (!_closing && _allRevealed && !_holdOverlay && elapsed >= _durationMs + 1100)
            _ = CloseAfterAsync(0);

        UpdateParticles(dt);
    }

    private bool UpdateReel(Reel reel, double elapsed)
    {
        double t = Math.Clamp(elapsed / reel.Duration, 0, 1);
        double eased = 1 - Math.Pow(1 - t, 2.2);
        double item = reel.ItemHeight;
        int last = reel.Sequence.Length - 1;

        double pos = reel.Distance * eased;
        int index = Math.Min((int)(pos / item), last);
        double frac = index >= last ? 0 : (pos - index * item) / item;

        if (index != reel.Index)
        {
            if (reel.Index >= 0 && _soundEnabled)
                SoundService.PlayTick();

            reel.Index = index;
            reel.Labels[0].Text = index > 0 ? reel.Sequence[index - 1] : NextIdle(null, reel.Sequence[last]);
            reel.Labels[1].Text = reel.Sequence[index];
            reel.Labels[2].Text = index + 1 <= last ? reel.Sequence[index + 1] : NextIdle(reel.Sequence[index], reel.Sequence[last]);
        }

        reel.StripTranslate.Y = -(0.7 + frac) * item;
        reel.Slots[0].Opacity = 0.35 * (1 - frac);
        reel.Slots[1].Opacity = 1 - 0.65 * frac;
        reel.Slots[2].Opacity = 0.35 + 0.65 * frac;

        if (t >= 1)
        {
            Land(reel);
            return true;
        }

        return false;
    }

    private void Land(Reel reel)
    {
        reel.Landed = true;
        reel.Labels[1].Text = reel.Sequence[^1];
        reel.StripTranslate.Y = -0.7 * reel.ItemHeight;
        reel.Slots[0].Opacity = 0;
        reel.Slots[1].Opacity = 1;
        reel.Slots[2].Opacity = 0;

        reel.Host.BorderBrush = ResourceBrush("AccentBrush");

        if (_soundEnabled)
            SoundService.PlayLand();

        _ = AnimationHelper.TransformAsync(reel.Host, new TransformState(1.08), AnimationHelper.Identity, 380, Ease.BackOut);
        _ = AnimationHelper.OpacityAsync(reel.Glow, 0, 0.14, 240);
        SpawnParticles(reel, 8);
    }

    private void OnAllRevealed()
    {
        if (_allRevealed) return;
        _allRevealed = true;

        if (_speechEnabled)
            SoundService.SpeakResults(_ids);

        if (_holdOverlay)
        {
            HintText.Text = "点击空白处或按 Esc / Space 返回";
            ActionBar.IsVisible = true;
            _ = AnimationHelper.FadeSlideInAsync(ActionBar, 10, 220);
        }
    }

    private void SpawnParticles(Reel reel, int count)
    {
        if (ParticleLayer is null) return;
        int allowed = Math.Min(count, Math.Max(0, 56 - _particles.Count));
        if (allowed <= 0) return;
        var origin = reel.Host.TranslatePoint(new Point(reel.Width / 2, reel.Height / 2), ParticleLayer);
        if (origin is null) return;

        for (int i = 0; i < allowed; i++)
        {
            double angle = Random.Shared.NextDouble() * Math.PI * 2;
            double halfW = reel.Width / 2;
            double halfH = reel.Height / 2;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            double scale = Math.Min(
                Math.Abs(cos) > 0.0001 ? halfW / Math.Abs(cos) : double.MaxValue,
                Math.Abs(sin) > 0.0001 ? halfH / Math.Abs(sin) : double.MaxValue);
            double startX = origin.Value.X + cos * scale;
            double startY = origin.Value.Y + sin * scale;

            double speed = 180 + Random.Shared.NextDouble() * 580;
            double size = 6 + Random.Shared.NextDouble() * 9;
            var rotate = new RotateTransform(0);
            var translate = new TranslateTransform(startX, startY);
            var shape = new Border
            {
                Width = size,
                Height = size * (0.4 + Random.Shared.NextDouble() * 0.6),
                CornerRadius = new CornerRadius(size / 4),
                Background = ParticleBrush(i),
                IsHitTestVisible = false,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RenderTransform = new TransformGroup { Children = { rotate, translate } }
            };

            ParticleLayer.Children.Add(shape);
            _particles.Add(new Particle
            {
                Visual = shape,
                Rotate = rotate,
                Translate = translate,
                X = startX,
                Y = startY,
                VX = cos * speed,
                VY = sin * speed - 220,
                MaxLife = 680 + Random.Shared.NextDouble() * 680,
                Rotation = Random.Shared.NextDouble() * 360,
                Spin = (Random.Shared.NextDouble() - 0.5) * 720
            });
        }
    }

    private void UpdateParticles(double dt)
    {
        if (_particles.Count == 0) return;

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Life += dt;
            if (p.Life >= p.MaxLife)
            {
                ParticleLayer.Children.Remove(p.Visual);
                _particles.RemoveAt(i);
                continue;
            }

            double seconds = dt / 1000.0;
            p.VY += 1100 * seconds;
            p.X += p.VX * seconds;
            p.Y += p.VY * seconds;
            p.Rotation += p.Spin * seconds;

            p.Visual.Opacity = 1 - p.Life / p.MaxLife;
            p.Rotate.Angle = p.Rotation;
            p.Translate.X = p.X;
            p.Translate.Y = p.Y;
        }
    }

    private void HandleAction()
    {
        if (_closing) return;

        if (_allRevealed)
        {
            _ = CloseAfterAsync(0);
            return;
        }

        foreach (var reel in _reels.Where(r => !r.Landed))
            Land(reel);

        OnAllRevealed();

        if (!_holdOverlay)
            _ = CloseAfterAsync(850);
    }

    private async Task CloseAfterAsync(int delay)
    {
        if (_closing) return;
        _closing = true;

        if (delay > 0) await Task.Delay(delay);

        _timer.Stop();
        await AnimationHelper.TweenAsync(220, t => Opacity = 1 - t, Ease.CubicOut);
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
