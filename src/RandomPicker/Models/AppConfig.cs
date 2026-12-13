using System.Text;
using System.Text.Json.Serialization;

namespace RandomPicker.Models;

/// <summary>程序配置，序列化到 exe 同目录的 config.json。</summary>
public sealed class AppConfig
{
    /// <summary>Dark / Light</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>本次抽取人数（1~10）</summary>
    public int Count { get; set; } = 3;

    /// <summary>全屏滚动时长（毫秒），界面滑杆限制 3000~5000</summary>
    public int DurationMs { get; set; } = 4000;

    /// <summary>是否与上一次抽取结果完全不重合</summary>
    public bool AvoidLast { get; set; } = true;

    /// <summary>本轮内不重复（无放回轮询）</summary>
    public bool NoRepeatRound { get; set; } = false;

    /// <summary>本轮已抽中学号</summary>
    public List<string> RoundUsed { get; set; } = new();

    /// <summary>分组筛选：ALL / ALTERNATE / 组前缀</summary>
    public string GroupFilter { get; set; } = "ALL";

    /// <summary>全屏定格后停留，等待点击或按键返回</summary>
    public bool HoldOverlay { get; set; } = true;

    /// <summary>主窗口是否始终置顶</summary>
    public bool AlwaysOnTop { get; set; } = false;

    /// <summary>滚轮与定格音效</summary>
    public bool SoundEnabled { get; set; } = true;

    /// <summary>结果语音播报（TTS）</summary>
    public bool SpeechEnabled { get; set; } = false;

    /// <summary>是否跳过全屏动画直接出结果</summary>
    public bool Instant { get; set; } = false;

    /// <summary>是否使用伪 C++ 脚本决定抽取结果</summary>
    public bool UseScript { get; set; } = false;

    /// <summary>伪 C++ 脚本源码</summary>
    public string Script { get; set; } = ScriptPresets.SimpleRandom;

    /// <summary>抽取池</summary>
    public List<string> Pool { get; set; } = ScriptPresets.DefaultPool;

    /// <summary>上一次抽取结果，用于“不与上次重复”</summary>
    public List<string> LastResult { get; set; } = new();
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppConfig))]
internal partial class AppJsonContext : JsonSerializerContext { }

public static class ScriptPresets
{
    public static List<string> DefaultPool =>
        Enumerable.Range(1, 30).Select(i => "A" + i)
            .Concat(Enumerable.Range(1, 30).Select(i => "B" + i))
            .ToList();

    private static string EscapeString(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string BuildHeader(string title, AppConfig config)
    {
        string animText = config.Instant ? "瞬间出结果" : $"{config.DurationMs / 1000.0:0.0}s 滚动";
        string repeatText = config.NoRepeatRound
            ? $"本轮不重(已抽 {config.RoundUsed.Count} 人)"
            : (config.AvoidLast ? "避上批" : "不限");
        string groupText = config.GroupFilter switch
        {
            "ALL" => "全部",
            "ALTERNATE" => "各组交替",
            _ => $"仅 {config.GroupFilter} 组"
        };
        string holdText = config.HoldOverlay ? "开启" : "关闭";
        string audioText = $"{(config.SoundEnabled ? "音效开" : "音效关")}/{(config.SpeechEnabled ? "播报开" : "播报关")}";

        return $"""
            // {title}（跟随当前设置实时生成）
            // 抽取人数: {config.Count} | 分组: {groupText} | 去重: {repeatText} | 动画: {animText} | 定格停留: {holdText} | {audioText}
            int targetCount = {config.Count};
            bool avoidLast = {(config.AvoidLast ? "true" : "false")};
            bool noRepeatRound = {(config.NoRepeatRound ? "true" : "false")};
            string groupFilter = "{EscapeString(config.GroupFilter)}";
            """;
    }

    private static void AppendExclusionChecks(StringBuilder sb, AppConfig config, string indent)
    {
        if (config.NoRepeatRound && config.RoundUsed.Count > 0)
        {
            string usedItems = string.Join(", ", config.RoundUsed.Select(id => $"\"{EscapeString(id)}\""));
            sb.AppendLine($"{indent}string roundUsed[] = {{ {usedItems} }};");
            sb.AppendLine($"{indent}if (noRepeatRound) {{");
            sb.AppendLine($"{indent}    for (int j = 0; j < size(roundUsed); j++) {{");
            sb.AppendLine($"{indent}        if (roundUsed[j] == id) {{ duplicate = true; break; }}");
            sb.AppendLine($"{indent}    }}");
            sb.AppendLine($"{indent}}}");
        }
        else if (config.AvoidLast && config.LastResult.Count > 0)
        {
            string items = string.Join(", ", config.LastResult.Select(id => $"\"{EscapeString(id)}\""));
            sb.AppendLine($"{indent}string lastResult[] = {{ {items} }};");
            sb.AppendLine($"{indent}if (avoidLast) {{");
            sb.AppendLine($"{indent}    for (int j = 0; j < size(lastResult); j++) {{");
            sb.AppendLine($"{indent}        if (lastResult[j] == id) {{ duplicate = true; break; }}");
            sb.AppendLine($"{indent}    }}");
            sb.AppendLine($"{indent}}}");
        }
    }

    private static void AppendGroupFilterCheck(StringBuilder sb, AppConfig config, string indent)
    {
        if (config.GroupFilter is not ("ALL" or "ALTERNATE") && !string.IsNullOrEmpty(config.GroupFilter))
        {
            sb.AppendLine($"{indent}if (size(id) == 0 || id[0] != groupFilter[0]) continue;");
        }
    }

    /// <summary>根据当前界面设置动态生成可执行的伪 C++ 抽取脚本。</summary>
    public static string Build(int presetIndex, AppConfig config)
    {
        var sb = new StringBuilder();
        bool effectiveAlternate = presetIndex == 1 || (presetIndex == 0 && config.GroupFilter == "ALTERNATE");

        if (presetIndex == 2)
        {
            sb.AppendLine(BuildHeader("只抽奇数序号", config));
            sb.AppendLine();
            sb.AppendLine("string seen[10];");
            sb.AppendLine("int used = 0;");
            sb.AppendLine("int guard = 0;");
            sb.AppendLine("int picked = 0;");
            sb.AppendLine("while (poolSize() > 0 && picked < targetCount && guard < 10000) {");
            sb.AppendLine("    guard++;");
            sb.AppendLine("    string id = poolAt(rand() % poolSize());");
            AppendGroupFilterCheck(sb, config, "    ");
            sb.AppendLine("    int numberInGroup = 0;");
            sb.AppendLine("    for (int i = 1; i < size(id); i++) {");
            sb.AppendLine("        numberInGroup = numberInGroup * 10 + (id[i] - '0');");
            sb.AppendLine("    }");
            sb.AppendLine("    if (numberInGroup % 2 == 0) continue;");
            sb.AppendLine("    bool duplicate = false;");
            sb.AppendLine("    for (int j = 0; j < used; j++) {");
            sb.AppendLine("        if (seen[j] == id) { duplicate = true; break; }");
            sb.AppendLine("    }");
            AppendExclusionChecks(sb, config, "    ");
            sb.AppendLine("    if (!duplicate) {");
            sb.AppendLine("        seen[used] = id;");
            sb.AppendLine("        used++;");
            sb.AppendLine("        output(id);");
            sb.AppendLine("        picked++;");
            sb.AppendLine("    }");
            sb.Append("}");
            return sb.ToString();
        }

        if (presetIndex == 3)
        {
            sb.AppendLine(BuildHeader("空白模板", config));
            sb.AppendLine("// 在下方编写你的自定义抽取逻辑，调用 output(id) 输出学号");
            sb.AppendLine();
            sb.AppendLine("for (int i = 0; i < targetCount && i < poolSize(); i++) {");
            sb.AppendLine("    output(poolAt(i));");
            sb.Append("}");
            return sb.ToString();
        }

        if (effectiveAlternate)
        {
            var prefixes = config.Pool
                .Where(id => !string.IsNullOrEmpty(id))
                .Select(id => id[..1])
                .Distinct(StringComparer.Ordinal)
                .Take(2)
                .ToList();
            string g0 = EscapeString(prefixes.Count > 0 ? prefixes[0] : "A");
            string g1 = EscapeString(prefixes.Count > 1 ? prefixes[1] : (g0 == "A" ? "B" : "A"));

            sb.AppendLine(BuildHeader($"{g0}/{g1} 交替抽取", config));
            sb.AppendLine($"string groupA = \"{g0}\";");
            sb.AppendLine($"string groupB = \"{g1}\";");
            sb.AppendLine();
            sb.AppendLine("string seen[10];");
            sb.AppendLine("int used = 0;");
            sb.AppendLine("if (poolSize() > 0) {");
            sb.AppendLine("    for (int i = 0; i < targetCount; i++) {");
            sb.AppendLine("        string prefix = (i % 2 == 0) ? groupA : groupB;");
            sb.AppendLine("        for (int retry = 0; retry < 300; retry++) {");
            sb.AppendLine("            string id = poolAt(rand(0, poolSize() - 1));");
            sb.AppendLine("            if (id[0] != prefix[0]) continue;");
            sb.AppendLine("            bool duplicate = false;");
            sb.AppendLine("            for (int j = 0; j < used; j++) {");
            sb.AppendLine("                if (seen[j] == id) { duplicate = true; break; }");
            sb.AppendLine("            }");
            AppendExclusionChecks(sb, config, "            ");
            sb.AppendLine("            if (!duplicate) {");
            sb.AppendLine("                seen[used] = id;");
            sb.AppendLine("                used++;");
            sb.AppendLine("                output(id);");
            sb.AppendLine("                break;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.Append("}");
            return sb.ToString();
        }

        sb.AppendLine(BuildHeader("简单随机 · 等概率", config));
        sb.AppendLine();
        sb.AppendLine("string seen[10];");
        sb.AppendLine("int used = 0;");
        sb.AppendLine("if (poolSize() > 0) {");
        sb.AppendLine("    for (int i = 0; i < targetCount; i++) {");
        sb.AppendLine("        for (int retry = 0; retry < 1000; retry++) {");
        sb.AppendLine("            string id = poolAt(rand() % poolSize());");
        AppendGroupFilterCheck(sb, config, "            ");
        sb.AppendLine("            bool duplicate = false;");
        sb.AppendLine("            for (int j = 0; j < used; j++) {");
        sb.AppendLine("                if (seen[j] == id) { duplicate = true; break; }");
        sb.AppendLine("            }");
        AppendExclusionChecks(sb, config, "            ");
        sb.AppendLine("            if (!duplicate) {");
        sb.AppendLine("                seen[used] = id;");
        sb.AppendLine("                used++;");
        sb.AppendLine("                output(id);");
        sb.AppendLine("                break;");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.Append("}");
        return sb.ToString();
    }

    public const string SimpleRandom = """
        // 简单随机：每条学号等概率，单次内不重复
        // rand()     返回 0~32767 的随机整数
        // rand(a,b)  返回 [a,b] 区间内的随机整数
        // number()   获取本次抽取人数
        // poolSize() 获取抽取池人数
        // poolAt(i)  获取抽取池第 i 个学号（从 0 开始）
        // output(id) 输出一个学号
        // log(text)  输出一行调试信息到界面

        string seen[10];
        int used = 0;
        for (int i = 0; i < number(); i++) {
            for (int retry = 0; retry < 1000; retry++) {
                string id = poolAt(rand() % poolSize());
                bool duplicate = false;
                for (int j = 0; j < used; j++) {
                    if (seen[j] == id) { duplicate = true; break; }
                }
                if (!duplicate) {
                    seen[used] = id;
                    used++;
                    output(id);
                    break;
                }
            }
        }
        """;

    public const string AlternateGroups = """
        // A/B 交替抽取：先抽一个 A 组，再抽一个 B 组
        string seen[10];
        int used = 0;
        for (int i = 0; i < number(); i++) {
            string prefix = (i % 2 == 0) ? "A" : "B";
            for (int retry = 0; retry < 200; retry++) {
                string id = poolAt(rand(0, poolSize() - 1));
                if (id[0] != prefix[0]) continue;
                bool duplicate = false;
                for (int j = 0; j < used; j++) {
                    if (seen[j] == id) { duplicate = true; break; }
                }
                if (!duplicate) {
                    seen[used] = id;
                    used++;
                    output(id);
                    break;
                }
            }
        }
        """;

    public const string OddIndexOnly = """
        // 只抽奇数序号：演示 while / for / 字符运算 / 数组
        string seen[10];
        int used = 0;
        int guard = 0;
        int picked = 0;
        while (picked < number() && guard < 10000) {
            guard++;
            string id = poolAt(rand() % poolSize());
            int numberInGroup = 0;
            for (int i = 1; i < size(id); i++) {
                numberInGroup = numberInGroup * 10 + (id[i] - '0');
            }
            if (numberInGroup % 2 == 0) continue;
            bool duplicate = false;
            for (int j = 0; j < used; j++) {
                if (seen[j] == id) { duplicate = true; break; }
            }
            if (!duplicate) {
                seen[used] = id;
                used++;
                output(id);
                picked++;
            }
        }
        """;
}
