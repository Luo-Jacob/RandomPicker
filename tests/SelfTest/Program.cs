using RandomPicker.Models;
using RandomPicker.Services;
using RandomPicker.Services.Script;

int failed = 0;
var pool = ScriptPresets.DefaultPool;

void Check(string name, bool ok, string? detail = null)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail is null ? "" : "  -> " + detail)}");
    if (!ok) failed++;
}

// 1. 默认脚本：输出数量 == number()，且都在池内、单次不重复
var simple = CppScript.Compile(ScriptPresets.SimpleRandom).Execute(pool, 5);
Check("默认脚本输出 5 个", simple.Outputs.Count == 5, string.Join(",", simple.Outputs));
Check("默认脚本输出合法且不重复", simple.Outputs.Distinct().Count() == 5 && simple.Outputs.All(pool.Contains));

// 2. A/B 交替脚本
var alternate = CppScript.Compile(ScriptPresets.AlternateGroups).Execute(pool, 4);
Check("A/B 交替脚本", alternate.Outputs.Count == 4 &&
    alternate.Outputs[0].StartsWith('A') && alternate.Outputs[1].StartsWith('B') &&
    alternate.Outputs[2].StartsWith('A') && alternate.Outputs[3].StartsWith('B'), string.Join(",", alternate.Outputs));

// 3. 字符运算 / while / 数组 / 字符串下标
var odd = CppScript.Compile(ScriptPresets.OddIndexOnly).Execute(pool, 3);
Check("奇数序号脚本", odd.Outputs.Count == 3 && odd.Outputs.All(id => int.Parse(id[1..]) % 2 == 1), string.Join(",", odd.Outputs));

// 4. 函数 / 递归 / 三元 / 复合赋值
var advanced = CppScript.Compile("""
    int fact(int n) { if (n <= 1) return 1; return n * fact(n - 1); }
    int mainLogic() {
        int total = 0;
        for (int i = 1; i <= 5; i++) total += fact(i);
        return total;
    }
    int value = mainLogic();
    log(to_string(value));
    """).Execute(pool, 1);
Check("函数与递归", advanced.Logs.LastOrDefault() == "153", string.Join("|", advanced.Logs));

// 5. 数组初始化、size()、substr()
var arrays = CppScript.Compile("""
    string ids[] = {"A1", "B2", "A3"};
    for (int i = 0; i < size(ids); i++) output(ids[i]);
    log(ids[1].substr(0, 1));
    """).Execute(pool, 3);
Check("数组与成员方法", arrays.Outputs.SequenceEqual(new[] { "A1", "B2", "A3" }) && arrays.Logs.Contains("B"), string.Join(",", arrays.Outputs));

// 6. 语法错误要带行号
try
{
    CppScript.Compile("int x = ;");
    Check("语法错误检测", false);
}
catch (ScriptSyntaxException ex)
{
    Check("语法错误检测", ex.Message.Contains("第 1 行"), ex.Message);
}

// 7. 引擎层：单次不重复 + 不与上次重复
var config = new AppConfig { Count = 5, AvoidLast = true, LastResult = pool.Take(10).ToList(), UseScript = false };
var outcome = DrawEngine.Draw(config);
Check("引擎排除上次结果", outcome.Ids.Count == 5 && outcome.Ids.Distinct().Count() == 5 && !outcome.Ids.Intersect(config.LastResult).Any(), string.Join(",", outcome.Ids));

// 8. 脚本输出重复时引擎兜底
var dupConfig = new AppConfig
{
    Count = 3, UseScript = true, AvoidLast = false,
    Script = "output(\"A1\"); output(\"A1\"); output(\"B2\");"
};
var dupOutcome = DrawEngine.Draw(dupConfig);
Check("脚本重复输出被去重并补足", dupOutcome.Ids.Count == 3 && dupOutcome.Ids.Distinct().Count() == 3 && dupOutcome.Warnings.Count > 0, string.Join(",", dupOutcome.Ids));

// 9. ConfigService 清空抽取池持久化校验
var configSvc = new ConfigService();
var origConfigJson = File.Exists(ConfigService.ConfigPath) ? File.ReadAllText(ConfigService.ConfigPath) : null;
try
{
    var emptyPoolConfig = new AppConfig { Pool = new List<string>() };
    configSvc.Save(emptyPoolConfig);
    var reloaded = configSvc.Load();
    Check("清空抽取池后重新加载仍为空", reloaded.Pool.Count == 0, $"Pool.Count={reloaded.Pool.Count}");
}
finally
{
    if (origConfigJson is not null) File.WriteAllText(ConfigService.ConfigPath, origConfigJson);
    else if (File.Exists(ConfigService.ConfigPath)) File.Delete(ConfigService.ConfigPath);
}

// 10. 实时同步脚本编译与执行校验
var syncCfg = new AppConfig
{
    Count = 4,
    DurationMs = 4500,
    AvoidLast = true,
    LastResult = new List<string> { "A1", "B2", "A3" },
    Pool = pool
};
for (int preset = 0; preset <= 3; preset++)
{
    var built = ScriptPresets.Build(preset, syncCfg);
    var compiled = CppScript.Compile(built).Execute(pool, syncCfg.Count);
    bool ok = compiled.Outputs.Count == syncCfg.Count &&
              compiled.Outputs.Distinct().Count() == syncCfg.Count &&
              (preset == 3 || !compiled.Outputs.Intersect(syncCfg.LastResult).Any());
    Check($"实时同步脚本预设 {preset} 编译并执行", ok, string.Join(",", compiled.Outputs));
}

// 11. 本轮不重复（无放回轮询）与自动新一轮
var smallPool = new List<string> { "A1", "A2", "A3", "B1" };
var roundCfg = new AppConfig { Count = 2, NoRepeatRound = true, AvoidLast = false, Pool = smallPool };
var r1 = DrawEngine.Draw(roundCfg);
roundCfg.RoundUsed.AddRange(r1.Ids);
roundCfg.LastResult = r1.Ids.ToList();
var r2 = DrawEngine.Draw(roundCfg);
roundCfg.RoundUsed.AddRange(r2.Ids);
roundCfg.LastResult = r2.Ids.ToList();
var r3 = DrawEngine.Draw(roundCfg);
Check("本轮不重复两批覆盖全员且第3批自动重置",
    !r1.RoundReset && !r2.RoundReset &&
    r1.Ids.Concat(r2.Ids).Distinct().Count() == 4 &&
    r3.RoundReset && r3.Ids.Count == 2,
    $"R1={string.Join(",", r1.Ids)} R2={string.Join(",", r2.Ids)} R3={string.Join(",", r3.Ids)}");

// 12. 分组筛选（仅 A 组 / 各组交替）
var groupACfg = new AppConfig { Count = 4, GroupFilter = "A", AvoidLast = false, Pool = pool };
var groupAOut = DrawEngine.Draw(groupACfg);
Check("分组筛选仅 A 组", groupAOut.Ids.Count == 4 && groupAOut.Ids.All(id => id.StartsWith('A')), string.Join(",", groupAOut.Ids));

var altCfg = new AppConfig { Count = 4, GroupFilter = "ALTERNATE", AvoidLast = false, Pool = pool };
var altOut = DrawEngine.Draw(altCfg);
Check("分组筛选各组交替",
    altOut.Ids.Count == 4 && altOut.Ids[0].StartsWith('A') && altOut.Ids[1].StartsWith('B') &&
    altOut.Ids[2].StartsWith('A') && altOut.Ids[3].StartsWith('B'),
    string.Join(",", altOut.Ids));

// 13. 实时脚本含本轮不重 + 分组筛选
var syncRoundCfg = new AppConfig
{
    Count = 3, NoRepeatRound = true, GroupFilter = "A",
    RoundUsed = new List<string> { "A1", "A2" }, Pool = pool
};
var builtRound = ScriptPresets.Build(0, syncRoundCfg);
var execRound = CppScript.Compile(builtRound).Execute(pool, 3);
Check("实时同步脚本含本轮不重与分组筛选",
    execRound.Outputs.Count == 3 &&
    execRound.Outputs.All(id => id.StartsWith('A')) &&
    !execRound.Outputs.Intersect(syncRoundCfg.RoundUsed).Any(),
    string.Join(",", execRound.Outputs));

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
