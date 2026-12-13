using RandomPicker.Models;
using RandomPicker.Services.Script;

namespace RandomPicker.Services;

public sealed class DrawException(string message) : Exception(message) { }

public sealed record DrawOutcome(
    IReadOnlyList<string> Ids,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> ScriptLogs,
    bool RoundReset = false);

/// <summary>抽取业务核心。脚本与默认随机都经过同一套"分组筛选 / 本轮不重 / 避开上批 / 单次不重"校验。</summary>
public static class DrawEngine
{
    public static DrawOutcome Draw(AppConfig config)
    {
        var warnings = new List<string>();
        var pool = config.Pool.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        if (pool.Count == 0)
            throw new DrawException("抽取池是空的，请先添加学号。");

        int count = Math.Clamp(config.Count, 1, 10);
        var candidates = new List<string>(pool);
        string groupFilter = string.IsNullOrWhiteSpace(config.GroupFilter) ? "ALL" : config.GroupFilter.Trim();

        if (groupFilter is not ("ALL" or "ALTERNATE"))
        {
            var filtered = candidates.Where(id => id.StartsWith(groupFilter, StringComparison.Ordinal)).ToList();
            if (filtered.Count > 0)
                candidates = filtered;
            else
                warnings.Add($"分组“{groupFilter}”暂无学号，已自动使用全部名单。");
        }

        bool roundReset = false;
        if (config.NoRepeatRound)
        {
            var remaining = candidates.Where(id => !config.RoundUsed.Contains(id, StringComparer.Ordinal)).ToList();
            if (remaining.Count >= count)
            {
                candidates = remaining;
            }
            else
            {
                roundReset = true;
                warnings.Add("本轮候选人数不足，已自动开启新一轮。");
                if (config.AvoidLast && config.LastResult.Count > 0)
                {
                    var notLast = candidates.Where(id => !config.LastResult.Contains(id, StringComparer.Ordinal)).ToList();
                    if (notLast.Count >= count)
                        candidates = notLast;
                }
            }
        }
        else if (config.AvoidLast && config.LastResult.Count > 0)
        {
            var remaining = candidates.Where(id => !config.LastResult.Contains(id, StringComparer.Ordinal)).ToList();
            if (remaining.Count >= count)
                candidates = remaining;
            else
                warnings.Add($"排除上次结果后仅剩 {remaining.Count} 人，已自动放宽“不与上次重复”。");
        }

        if (candidates.Count < count)
        {
            warnings.Add($"候选池只有 {candidates.Count} 人，不足 {config.Count} 人，本次按实际人数抽取。");
            count = candidates.Count;
        }

        var logs = new List<string>();
        List<string> selected;
        if (config.UseScript)
        {
            try
            {
                var compiled = CppScript.Compile(config.Script);
                var run = compiled.Execute(candidates, count);
                logs.AddRange(run.Logs);
                selected = ValidateScriptOutputs(run.Outputs, candidates, count, warnings);
            }
            catch (ScriptSyntaxException ex)
            {
                throw new DrawException("脚本错误：" + ex.Message);
            }
            catch (Exception ex)
            {
                throw new DrawException("脚本执行失败：" + ex.Message);
            }
        }
        else if (groupFilter == "ALTERNATE")
        {
            selected = PickAlternating(candidates, count);
        }
        else
        {
            selected = Shuffle(candidates).Take(count).ToList();
        }

        return new DrawOutcome(selected, warnings, logs, roundReset);
    }

    private static List<string> PickAlternating(List<string> candidates, int count)
    {
        var groups = candidates
            .GroupBy(id => id.Length > 0 ? id[..1] : "", StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Queue<string>(Shuffle(g.ToList())))
            .ToList();

        var result = new List<string>(count);
        while (result.Count < count && groups.Count > 0)
        {
            bool progressed = false;
            foreach (var q in groups)
            {
                if (q.Count > 0 && result.Count < count)
                {
                    result.Add(q.Dequeue());
                    progressed = true;
                }
            }
            if (!progressed) break;
        }
        return result;
    }

    private static List<string> ValidateScriptOutputs(
        IReadOnlyList<string> outputs,
        IReadOnlyList<string> candidates,
        int count,
        List<string> warnings)
    {
        var selected = new List<string>();
        foreach (var id in outputs)
        {
            if (selected.Count >= count) break;
            if (!candidates.Contains(id, StringComparer.Ordinal))
            {
                WarnOnce(warnings, $"脚本输出了候选池外的学号“{id}”，已忽略。");
                continue;
            }
            if (selected.Contains(id, StringComparer.Ordinal))
            {
                WarnOnce(warnings, $"脚本重复输出了“{id}”，已忽略以保证单次不重复。");
                continue;
            }
            selected.Add(id);
        }

        if (selected.Count < count)
        {
            WarnOnce(warnings, $"脚本只输出了 {selected.Count} 个有效学号，剩余名额已由系统随机补足。");
            foreach (var id in Shuffle(candidates.Where(id => !selected.Contains(id, StringComparer.Ordinal)).ToList()))
            {
                if (selected.Count >= count) break;
                selected.Add(id);
            }
        }
        return selected;
    }

    private static void WarnOnce(List<string> warnings, string message)
    {
        if (warnings.Count < 5 && !warnings.Contains(message, StringComparer.Ordinal))
            warnings.Add(message);
    }

    private static List<string> Shuffle(List<string> source)
    {
        var list = new List<string>(source);
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
