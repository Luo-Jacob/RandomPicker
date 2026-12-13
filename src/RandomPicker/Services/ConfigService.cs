using System.Text.Encodings.Web;
using System.Text.Json;
using RandomPicker.Models;

namespace RandomPicker.Services;

/// <summary>config.json 读写。使用源生成 JsonSerializerContext 以兼容 IL 裁剪。</summary>
public sealed class ConfigService
{
    private static readonly AppJsonContext JsonContext = new(new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    public static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                var fresh = new AppConfig();
                Save(fresh);
                return fresh;
            }

            var json = File.ReadAllText(ConfigPath);
            var config = JsonSerializer.Deserialize(json, JsonContext.AppConfig) ?? new AppConfig();
            Normalize(config);
            return config;
        }
        catch (Exception ex)
        {
            // 配置损坏时不阻塞启动：备份原文件后重建默认配置。
            try
            {
                if (File.Exists(ConfigPath))
                    File.Copy(ConfigPath, Path.Combine(AppContext.BaseDirectory, "config.bak.json"), true);
            }
            catch { /* 备份失败也要保证软件可用 */ }

            var fallback = new AppConfig();
            try { Save(fallback); } catch { /* 只读目录时仅内存运行 */ }
            LastError = $"config.json 读取失败，已重建默认配置：{ex.Message}";
            return fallback;
        }
    }

    public string? LastError { get; private set; }

    public void Save(AppConfig config)
    {
        Normalize(config);
        var temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonContext.AppConfig));
        File.Move(temp, ConfigPath, true);
    }

    private static void Normalize(AppConfig c)
    {
        c.Count = Math.Clamp(c.Count, 1, 10);
        c.DurationMs = Math.Clamp(c.DurationMs, 3000, 5000);
        c.Theme = c.Theme == "Light" ? "Light" : "Dark";
        c.Pool = (c.Pool ?? ScriptPresets.DefaultPool)
                       .Where(s => !string.IsNullOrWhiteSpace(s))
                       .Select(s => s.Trim())
                       .Distinct(StringComparer.Ordinal)
                       .ToList();
        c.RoundUsed = (c.RoundUsed ?? new List<string>())
                            .Where(s => !string.IsNullOrWhiteSpace(s))
                            .Select(s => s.Trim())
                            .Where(s => c.Pool.Contains(s, StringComparer.Ordinal))
                            .Distinct(StringComparer.Ordinal)
                            .ToList();
        c.GroupFilter = string.IsNullOrWhiteSpace(c.GroupFilter) ? "ALL" : c.GroupFilter.Trim();
        c.LastResult ??= new List<string>();
        c.Script ??= ScriptPresets.SimpleRandom;
    }
}
