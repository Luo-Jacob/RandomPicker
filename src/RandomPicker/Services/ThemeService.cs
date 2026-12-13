using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace RandomPicker.Services;

/// <summary>切换主题：替换语义 Color、渐变色标，并让 Fluent 控件跟随深浅色。</summary>
public static class ThemeService
{
    private static readonly (string Key, string Dark, string Light)[] Colors =
    [
        ("C_Bg0", "#0B0D12", "#F5F7FA"),
        ("C_Bg1", "#11141C", "#FFFFFF"),
        ("C_Surface", "#161A24", "#FFFFFF"),
        ("C_SurfaceAlt", "#1D2230", "#F1F4F9"),
        ("C_SurfaceHover", "#262C3D", "#E6EBF3"),
        ("C_SurfacePressed", "#191E2A", "#DCE3EE"),
        ("C_NavActive", "#262D3F", "#FFFFFF"),
        ("C_Border", "#262C3D", "#E2E7F0"),
        ("C_BorderStrong", "#374159", "#CBD4E3"),
        ("C_Text", "#F4F6FA", "#111827"),
        ("C_TextDim", "#8F9AB2", "#5B6578"),
        ("C_TextMuted", "#646F87", "#8893A8"),
        ("C_Accent", "#4F7CFF", "#3B66F5"),
        ("C_AccentHover", "#668EFF", "#2D56E3"),
        ("C_Accent2", "#6366F1", "#4F46E5"),
        ("C_Accent3", "#38BDF8", "#0284C7"),
        ("C_Glow", "#244F7CFF", "#1A3B66F5"),
        ("C_Success", "#22C55E", "#16A34A"),
        ("C_Danger", "#EF4444", "#DC2626"),
        ("C_DangerSoft", "#24EF4444", "#1ADC2626")
    ];

    private static void SetGradient(string key, params string[] colors)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true && value is GradientBrush brush)
        {
            for (int i = 0; i < brush.GradientStops.Count && i < colors.Length; i++)
                brush.GradientStops[i].Color = Color.Parse(colors[i]);
        }
    }

    public static void Apply(string? theme)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;
        bool light = theme == "Light";

        foreach (var (key, dark, lightColor) in Colors)
            resources[key] = Color.Parse(light ? lightColor : dark);

        // Fluent 控件（开关、滑块、输入框、滚动条）跟随深浅色
        if (Application.Current is { } app)
            app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;

        string bg0 = light ? "#F5F7FA" : "#0B0D12";
        string bg1 = light ? "#FFFFFF" : "#11141C";
        string accent = light ? "#3B66F5" : "#4F7CFF";
        string accent2 = light ? "#4F46E5" : "#6366F1";
        string accent3 = light ? "#0284C7" : "#38BDF8";

        SetGradient("PageBg", bg0, bg1);
        SetGradient("StageBg", light ? "#FFFFFF" : "#141822", light ? "#F8FAFD" : "#10131B");
        SetGradient("PrimaryBg", accent, accent2);
        SetGradient("AccentText", accent, accent3);
        SetGradient("Aurora1", accent, "#00" + accent[1..]);
        SetGradient("Aurora2", accent2, "#00" + accent2[1..]);
    }
}
