using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace RandomPicker.Services;

public readonly record struct TransformState(double Scale = 1, double Rotate = 0, double X = 0, double Y = 0);

/// <summary>缓动函数集合。</summary>
public static class Ease
{
    public static double Linear(double t) => t;
    public static double QuadOut(double t) => 1 - (1 - t) * (1 - t);
    public static double CubicOut(double t) => 1 - Math.Pow(1 - t, 3);
    public static double QuintOut(double t) => 1 - Math.Pow(1 - t, 5);

    public static double BackOut(double t)
    {
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }
}

/// <summary>基于 DispatcherTimer 的轻量补间引擎，避免依赖版本敏感的 XAML 动画 API。</summary>
public static class AnimationHelper
{
    private static readonly ConditionalWeakTable<Control, Dictionary<string, CancellationTokenSource>> Active = new();

    public static readonly TransformState Identity = new(1, 0, 0, 0);

    public static void Apply(Control control, TransformState state)
    {
        if (control.RenderTransform is TransformGroup group &&
            group.Children.Count == 3 &&
            group.Children[0] is ScaleTransform scale &&
            group.Children[1] is RotateTransform rotate &&
            group.Children[2] is TranslateTransform translate)
        {
            scale.ScaleX = state.Scale;
            scale.ScaleY = state.Scale;
            rotate.Angle = state.Rotate;
            translate.X = state.X;
            translate.Y = state.Y;
        }
        else
        {
            control.RenderTransform = new TransformGroup
            {
                Children =
                {
                    new ScaleTransform(state.Scale, state.Scale),
                    new RotateTransform(state.Rotate),
                    new TranslateTransform(state.X, state.Y)
                }
            };
        }
        control.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
    }

    /// <summary>通用补间：每帧把 0~1 的进度（已缓动）交给回调。同一 owner 的同一通道上的新动画会打断旧动画。</summary>
    public static Task TweenAsync(int milliseconds, Action<double> apply, Func<double, double>? ease = null, Control? owner = null, string channel = "default")
    {
        CancellationTokenSource cts = new();
        if (owner is not null)
        {
            var channels = Active.GetOrCreateValue(owner);
            if (channels.TryGetValue(channel, out var previous))
            {
                previous.Cancel();
            }
            channels[channel] = cts;
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        Func<double, double> easing = ease ?? Ease.CubicOut;

        void Stop(bool completed)
        {
            timer.Stop();
            timer.Tick -= Tick;
            if (owner is not null && Active.TryGetValue(owner, out var channels) &&
                channels.TryGetValue(channel, out var current) && ReferenceEquals(current, cts))
            {
                channels.Remove(channel);
            }
            completion.TrySetResult(completed);
        }

        void Tick(object? sender, EventArgs args)
        {
            if (cts.IsCancellationRequested)
            {
                Stop(false);
                return;
            }

            double t = Math.Clamp(stopwatch.Elapsed.TotalMilliseconds / Math.Max(1, milliseconds), 0, 1);
            apply(easing(t));

            if (t >= 1) Stop(true);
        }

        timer.Tick += Tick;
        timer.Start();
        return completion.Task;
    }

    public static Task TransformAsync(Control control, TransformState from, TransformState to, int milliseconds = 200, Func<double, double>? ease = null)
        => TweenAsync(milliseconds, t => Apply(control, Lerp(from, to, t)), ease, control, "transform");

    public static Task ScaleAsync(Control control, double from, double to, int milliseconds = 200, Func<double, double>? ease = null)
        => TransformAsync(control, new TransformState(from), new TransformState(to), milliseconds, ease);

    public static Task OpacityAsync(Control control, double from, double to, int milliseconds = 200)
        => TweenAsync(milliseconds, t => control.Opacity = from + (to - from) * t, Ease.CubicOut, control, "opacity");

    public static Task FadeSlideInAsync(Control control, double offsetY = 10, int milliseconds = 220)
    {
        control.Opacity = 0.75;
        Apply(control, new TransformState(1, 0, 0, offsetY));
        var t1 = OpacityAsync(control, 0.75, 1, milliseconds);
        var t2 = TransformAsync(control, new TransformState(1, 0, 0, offsetY), Identity, milliseconds, Ease.CubicOut);
        return Task.WhenAll(t1, t2);
    }

    public static Task HoverAsync(Control control, bool enter)
        => TransformAsync(control,
            new TransformState(enter ? 1 : 1.04, 0, 0, enter ? 0 : -2),
            new TransformState(enter ? 1.04 : 1, 0, 0, enter ? -2 : 0), 180, Ease.CubicOut);

    public static Task PressAsync(Control control, bool down)
        => TransformAsync(control,
            new TransformState(down ? 1.04 : 0.95),
            new TransformState(down ? 0.95 : 1.04), 110, Ease.CubicOut);

    /// <summary>弹出：带一点回弹和上浮，用于结果卡片。</summary>
    public static Task PopAsync(Control control, double from = 0.6, int milliseconds = 460)
        => TransformAsync(control, new TransformState(from, -4, 0, 16), Identity, milliseconds, Ease.BackOut);

    private static TransformState Lerp(TransformState a, TransformState b, double t) => new(
        a.Scale + (b.Scale - a.Scale) * t,
        a.Rotate + (b.Rotate - a.Rotate) * t,
        a.X + (b.X - a.X) * t,
        a.Y + (b.Y - a.Y) * t);
}
