using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using RandomPicker.Models;
using RandomPicker.Services;
using RandomPicker.Services.Script;

namespace RandomPicker.ViewModels;

public sealed class StudentItem(string id)
{
    public string Id { get; } = id;
}

public sealed record GroupOption(string Key, string Label);

public sealed class ResultItem
{
    public ResultItem(string id, int index)
    {
        Id = id;
        Index = index;
    }

    public string Id { get; }
    public int Index { get; }
    public string Order => (Index + 1).ToString("00");
}

public sealed class MainViewModel : ViewModelBase
{
    private readonly ConfigService _configService = new();
    private readonly AppConfig _config;
    private readonly DispatcherTimer _saveTimer;
    private DrawOutcome? _pending;
    private bool _isSyncingScript;
    private bool _isRefreshingGroups;
    private bool _saveDirty;
    private bool _scriptSyncDirty;

    private int _activeTab;
    private int _count;
    private int _durationMs;
    private bool _avoidLast;
    private bool _noRepeatRound;
    private bool _holdOverlay;
    private bool _alwaysOnTop;
    private bool _isSidebarMode;
    private bool _isAboutOpen;
    private bool _soundEnabled;
    private bool _speechEnabled;
    private bool _instant;
    private bool _useScript;
    private bool _autoSyncScript;
    private string _script = "";
    private int _selectedPreset;
    private GroupOption? _selectedGroupOption;
    private string _newStudent = "";
    private string _importText = "";
    private string _status = "已就绪 · 配置自动保存到 config.json";
    private string _scriptStatus = "✓ 已跟随当前设置实时同步";
    private bool _scriptStatusIsError;
    private bool _isBusy;
    private int _batchCount;
    private bool _hasResults;

    public MainViewModel()
    {
        _config = _configService.Load();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _saveTimer.Tick += (_, _) => FlushSave();
        ThemeService.Apply(_config.Theme);
        if (!string.IsNullOrEmpty(_configService.LastError))
            _status = _configService.LastError;

        _count = _config.Count;
        _durationMs = _config.DurationMs;
        _avoidLast = _config.AvoidLast;
        _noRepeatRound = _config.NoRepeatRound;
        _holdOverlay = _config.HoldOverlay;
        _alwaysOnTop = _config.AlwaysOnTop;
        _soundEnabled = _config.SoundEnabled;
        _speechEnabled = _config.SpeechEnabled;
        _instant = _config.Instant;
        _useScript = _config.UseScript;
        _script = _config.Script;

        foreach (var id in _config.Pool) Students.Add(new StudentItem(id));
        for (int i = 0; i < _config.LastResult.Count; i++)
            LastResultItems.Add(new ResultItem(_config.LastResult[i], i));

        RefreshGroupOptions(saveIfFallback: false);

        _selectedPreset = DetectPreset(_script, _config);
        if (_selectedPreset >= 0)
        {
            _autoSyncScript = true;
            SyncScriptWithSettings(save: false);
        }
        else
        {
            _autoSyncScript = false;
            _scriptStatus = "当前为自定义脚本（已暂停自动跟随）";
        }

        SelectTabCommand = new RelayCommand<string>(SelectTab);
        SetRepeatModeCommand = new RelayCommand<string>(SetRepeatMode);
        ResetRoundCommand = new RelayCommand(ResetRound);
        ToggleSidebarCommand = new RelayCommand(ToggleSidebar);
        OpenAboutCommand = new RelayCommand(() => IsAboutOpen = true);
        CloseAboutCommand = new RelayCommand(() => IsAboutOpen = false);
        StartDrawCommand = new RelayCommand(StartDraw, () => !IsBusy);
        AddStudentCommand = new RelayCommand(AddStudent);
        RemoveStudentCommand = new RelayCommand<StudentItem>(RemoveStudent);
        ResetPoolCommand = new RelayCommand(ResetPool);
        ClearPoolCommand = new RelayCommand(ClearPool);
        ImportCommand = new RelayCommand(ImportStudents);
        ValidateScriptCommand = new RelayCommand(ValidateScript);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        DecreaseCountCommand = new RelayCommand(() => Count--);
        IncreaseCountCommand = new RelayCommand(() => Count++);
        CopyResultsCommand = new RelayCommand(CopyResults);
    }

    private static int DetectPreset(string script, AppConfig config)
    {
        string[] legacy = [ScriptPresets.SimpleRandom, ScriptPresets.AlternateGroups, ScriptPresets.OddIndexOnly, "// 在这里写你的伪 C++ 抽取逻辑\n"];
        int idx = Array.IndexOf(legacy, script);
        if (idx >= 0) return idx;

        for (int i = 0; i < 4; i++)
        {
            if (string.Equals(script, ScriptPresets.Build(i, config), StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    public static string[] PresetNames => ["简单随机 · 等概率", "A/B 交替 · 分组", "奇数序号 · 进阶", "空白模板"];

    public ObservableCollection<StudentItem> Students { get; } = new();
    public ObservableCollection<ResultItem> Results { get; } = new();
    public ObservableCollection<ResultItem> LastResultItems { get; } = new();
    public ObservableCollection<GroupOption> GroupOptions { get; } = new();

    public event Action<DrawOutcome>? DrawRequested;
    public event Action? ResultApplied;
    public event Action<string>? ThemeChanged;
    public event Action<int>? TabChanged;
    public event Action<bool>? SidebarModeChanged;

    public int ActiveTab
    {
        get => _activeTab;
        set
        {
            int clamped = Math.Clamp(value, 0, 2);
            if (!SetProperty(ref _activeTab, clamped)) return;
            OnPropertyChanged(nameof(IsDrawTab));
            OnPropertyChanged(nameof(IsPoolTab));
            OnPropertyChanged(nameof(IsScriptTab));
            TabChanged?.Invoke(clamped);
        }
    }

    public bool IsDrawTab => ActiveTab == 0;
    public bool IsPoolTab => ActiveTab == 1;
    public bool IsScriptTab => ActiveTab == 2;

    public int Count
    {
        get => _count;
        set
        {
            var clamped = Math.Clamp(value, 1, 10);
            if (!SetProperty(ref _count, clamped)) return;
            _config.Count = clamped;
            SyncScriptIfEnabled(save: false);
            Save();
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(DrawSummaryText));
        }
    }

    public string CountText => $"{Count:00}";

    public int DurationMs
    {
        get => _durationMs;
        set
        {
            if (!SetProperty(ref _durationMs, value)) return;
            _config.DurationMs = value;
            if (_autoSyncScript) _scriptSyncDirty = true;
            ScheduleSave();
            OnPropertyChanged(nameof(DurationText));
            OnPropertyChanged(nameof(DrawSummaryText));
        }
    }

    public string DurationText => $"{DurationMs / 1000.0:0.0}s";

    public int RepeatMode => _noRepeatRound ? 2 : (_avoidLast ? 1 : 0);
    public bool IsRepeatOff => RepeatMode == 0;
    public bool IsRepeatAvoidLast => RepeatMode == 1;
    public bool IsRepeatRound => RepeatMode == 2;

    public bool AvoidLast
    {
        get => _avoidLast;
        set
        {
            if (!SetProperty(ref _avoidLast, value)) return;
            _config.AvoidLast = value;
            NotifyRepeatState();
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool NoRepeatRound
    {
        get => _noRepeatRound;
        set
        {
            if (!SetProperty(ref _noRepeatRound, value)) return;
            _config.NoRepeatRound = value;
            NotifyRepeatState();
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool HoldOverlay
    {
        get => _holdOverlay;
        set
        {
            if (!SetProperty(ref _holdOverlay, value)) return;
            _config.HoldOverlay = value;
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        set
        {
            if (!SetProperty(ref _alwaysOnTop, value)) return;
            _config.AlwaysOnTop = value;
            OnPropertyChanged(nameof(EffectiveTopmost));
            Save();
        }
    }

    public bool IsSidebarMode
    {
        get => _isSidebarMode;
        private set
        {
            if (!SetProperty(ref _isSidebarMode, value)) return;
            OnPropertyChanged(nameof(EffectiveTopmost));
            SidebarModeChanged?.Invoke(value);
        }
    }

    public bool EffectiveTopmost => IsSidebarMode || AlwaysOnTop;

    public bool IsAboutOpen
    {
        get => _isAboutOpen;
        set => SetProperty(ref _isAboutOpen, value);
    }

    public bool SoundEnabled
    {
        get => _soundEnabled;
        set
        {
            if (!SetProperty(ref _soundEnabled, value)) return;
            _config.SoundEnabled = value;
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool SpeechEnabled
    {
        get => _speechEnabled;
        set
        {
            if (!SetProperty(ref _speechEnabled, value)) return;
            _config.SpeechEnabled = value;
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool Instant
    {
        get => _instant;
        set
        {
            if (!SetProperty(ref _instant, value)) return;
            _config.Instant = value;
            SyncScriptIfEnabled(save: false);
            Save();
            OnPropertyChanged(nameof(DrawSummaryText));
        }
    }

    public GroupOption? SelectedGroupOption
    {
        get => _selectedGroupOption;
        set
        {
            if (!SetProperty(ref _selectedGroupOption, value) || _isRefreshingGroups) return;
            string key = value?.Key ?? "ALL";
            if (_config.GroupFilter == key) return;
            _config.GroupFilter = key;
            OnPropertyChanged(nameof(GroupBadgeText));
            OnPropertyChanged(nameof(HasGroupFilter));
            OnPropertyChanged(nameof(RoundStatusText));
            SyncScriptIfEnabled(save: false);
            Save();
        }
    }

    public bool UseScript
    {
        get => _useScript;
        set
        {
            if (!SetProperty(ref _useScript, value)) return;
            _config.UseScript = value;
            Save();
            OnPropertyChanged(nameof(ModeBadgeText));
        }
    }

    public bool AutoSyncScript
    {
        get => _autoSyncScript;
        set
        {
            if (!SetProperty(ref _autoSyncScript, value)) return;
            if (value)
            {
                if (_selectedPreset < 0)
                {
                    _selectedPreset = 0;
                    OnPropertyChanged(nameof(SelectedPreset));
                }
                SyncScriptWithSettings(save: true);
            }
            else
            {
                ScriptStatus = "已暂停跟随设置（手动编辑模式）";
                ScriptStatusIsError = false;
            }
        }
    }

    public string Script
    {
        get => _script;
        set
        {
            if (!SetProperty(ref _script, value)) return;
            _config.Script = value;
            if (!_isSyncingScript && _autoSyncScript)
            {
                _autoSyncScript = false;
                _scriptSyncDirty = false;
                OnPropertyChanged(nameof(AutoSyncScript));
                _scriptStatus = "已手动修改（已暂停跟随设置）";
                _scriptStatusIsError = false;
                OnPropertyChanged(nameof(ScriptStatus));
                OnPropertyChanged(nameof(ScriptStatusIsError));
            }
            ScheduleSave();
        }
    }

    public int SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (!SetProperty(ref _selectedPreset, value) || value < 0) return;
            if (!_autoSyncScript)
            {
                _autoSyncScript = true;
                OnPropertyChanged(nameof(AutoSyncScript));
            }
            SyncScriptWithSettings(save: true);
        }
    }

    public string NewStudent
    {
        get => _newStudent;
        set => SetProperty(ref _newStudent, value);
    }

    public string ImportText
    {
        get => _importText;
        set => SetProperty(ref _importText, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public string ScriptStatus
    {
        get => _scriptStatus;
        set => SetProperty(ref _scriptStatus, value);
    }

    public bool ScriptStatusIsError
    {
        get => _scriptStatusIsError;
        set => SetProperty(ref _scriptStatusIsError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            ((RelayCommand)StartDrawCommand).RaiseCanExecuteChanged();
        }
    }

    public bool HasResults
    {
        get => _hasResults;
        private set => SetProperty(ref _hasResults, value);
    }

    public double ResultCardWidth => Results.Count switch
    {
        1 => 360,
        2 => 300,
        3 => 256,
        4 => 224,
        <= 6 => 204,
        <= 8 => 182,
        _ => 170
    };

    public double ResultCardHeight => Results.Count switch
    {
        1 => 216,
        2 => 188,
        3 => 168,
        4 => 150,
        <= 6 => 136,
        <= 8 => 122,
        _ => 112
    };

    public double ResultFontSize => Results.Count switch
    {
        1 => 88,
        2 => 74,
        3 => 62,
        4 => 54,
        <= 6 => 46,
        <= 8 => 40,
        _ => 36
    };

    public bool HasPool => Students.Count > 0;
    public bool HasLastResults => LastResultItems.Count > 0;
    public bool HasRoundUsed => _config.RoundUsed.Count > 0;
    public bool HasGroupFilter => _config.GroupFilter != "ALL";
    public bool IsLightTheme => _config.Theme == "Light";

    public string PoolCountText => Students.Count.ToString("00");
    public string BatchCountText => _batchCount.ToString("00");
    public string LastResultText => LastResultItems.Count == 0 ? "暂无" : string.Join("  ", LastResultItems.Select(x => x.Id));
    public string GroupBadgeText => SelectedGroupOption is { Key: not "ALL" } opt ? opt.Label : "";

    public string RoundStatusText
    {
        get
        {
            var scoped = (_config.GroupFilter is not ("ALL" or "ALTERNATE"))
                ? _config.Pool.Where(id => id.StartsWith(_config.GroupFilter, StringComparison.Ordinal)).ToList()
                : _config.Pool;
            if (IsRepeatRound)
            {
                int remaining = scoped.Count(id => !_config.RoundUsed.Contains(id, StringComparer.Ordinal));
                return $"本轮剩余 {remaining} / {scoped.Count}";
            }
            return $"池内 {scoped.Count} 人";
        }
    }

    public string DrawSummaryText => Instant
        ? $"每次抽取 {Count} 人 · 瞬间出结果"
        : $"每次抽取 {Count} 人 · 滚动 {DurationText}";
    public string ModeBadgeText => UseScript ? "脚本模式" : "常规随机";
    public string ThemeButtonText => IsLightTheme ? "浅色" : "深色";
    public string ConfigPath => ConfigService.ConfigPath;

    public RelayCommand<string> SelectTabCommand { get; }
    public RelayCommand<string> SetRepeatModeCommand { get; }
    public RelayCommand ResetRoundCommand { get; }
    public RelayCommand ToggleSidebarCommand { get; }
    public RelayCommand OpenAboutCommand { get; }
    public RelayCommand CloseAboutCommand { get; }
    public RelayCommand StartDrawCommand { get; }
    public RelayCommand AddStudentCommand { get; }
    public RelayCommand<StudentItem> RemoveStudentCommand { get; }
    public RelayCommand ResetPoolCommand { get; }
    public RelayCommand ClearPoolCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand ValidateScriptCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand DecreaseCountCommand { get; }
    public RelayCommand IncreaseCountCommand { get; }
    public RelayCommand CopyResultsCommand { get; }

    private void NotifyRepeatState()
    {
        OnPropertyChanged(nameof(RepeatMode));
        OnPropertyChanged(nameof(IsRepeatOff));
        OnPropertyChanged(nameof(IsRepeatAvoidLast));
        OnPropertyChanged(nameof(IsRepeatRound));
        OnPropertyChanged(nameof(RoundStatusText));
        OnPropertyChanged(nameof(HasRoundUsed));
    }

    private void SetRepeatMode(string? mode)
    {
        int m = mode switch { "0" => 0, "2" => 2, _ => 1 };
        _avoidLast = m == 1;
        _noRepeatRound = m == 2;
        _config.AvoidLast = _avoidLast;
        _config.NoRepeatRound = _noRepeatRound;
        OnPropertyChanged(nameof(AvoidLast));
        OnPropertyChanged(nameof(NoRepeatRound));
        NotifyRepeatState();
        SyncScriptIfEnabled(save: false);
        Save();
    }

    private void ResetRound()
    {
        _config.RoundUsed.Clear();
        OnPropertyChanged(nameof(RoundStatusText));
        OnPropertyChanged(nameof(HasRoundUsed));
        SyncScriptIfEnabled(save: false);
        Save();
        Status = "已重置本轮记录，全员重新进入候选池";
    }

    private void RefreshGroupOptions(bool saveIfFallback)
    {
        _isRefreshingGroups = true;
        try
        {
            var prefixes = _config.Pool
                .Where(id => !string.IsNullOrEmpty(id))
                .Select(id => id[..1])
                .Distinct(StringComparer.Ordinal)
                .OrderBy(p => p, StringComparer.Ordinal)
                .Take(10)
                .ToList();

            GroupOptions.Clear();
            GroupOptions.Add(new GroupOption("ALL", "全部名单"));
            if (prefixes.Count >= 2)
                GroupOptions.Add(new GroupOption("ALTERNATE", "各组交替"));
            foreach (var p in prefixes)
                GroupOptions.Add(new GroupOption(p, $"仅 {p} 组"));

            var match = GroupOptions.FirstOrDefault(g => g.Key == _config.GroupFilter);
            if (match is null)
            {
                match = GroupOptions[0];
                _config.GroupFilter = "ALL";
                if (saveIfFallback) Save();
            }
            _selectedGroupOption = match;
            OnPropertyChanged(nameof(SelectedGroupOption));
            OnPropertyChanged(nameof(GroupBadgeText));
            OnPropertyChanged(nameof(HasGroupFilter));
            OnPropertyChanged(nameof(RoundStatusText));
        }
        finally
        {
            _isRefreshingGroups = false;
        }
    }

    private void SyncScriptIfEnabled(bool save)
    {
        if (_autoSyncScript)
            SyncScriptWithSettings(save);
    }

    private void SyncScriptWithSettings(bool save)
    {
        int preset = Math.Clamp(_selectedPreset < 0 ? 0 : _selectedPreset, 0, 3);
        string generated = ScriptPresets.Build(preset, _config);
        _isSyncingScript = true;
        try
        {
            if (!string.Equals(_script, generated, StringComparison.Ordinal))
            {
                _script = generated;
                _config.Script = generated;
                OnPropertyChanged(nameof(Script));
            }
            _scriptStatus = "✓ 已跟随当前设置实时同步";
            _scriptStatusIsError = false;
            OnPropertyChanged(nameof(ScriptStatus));
            OnPropertyChanged(nameof(ScriptStatusIsError));
            if (save) Save();
        }
        finally
        {
            _isSyncingScript = false;
        }
    }

    public void SelectTab(string? tab)
    {
        ActiveTab = tab?.ToLowerInvariant() switch
        {
            "1" or "pool" => 1,
            "2" or "script" => 2,
            _ => 0
        };
    }

    public void SetTheme(string theme)
    {
        string target = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        if (_config.Theme == target) return;
        _config.Theme = target;
        ThemeService.Apply(_config.Theme);
        Save();
        OnPropertyChanged(nameof(ThemeButtonText));
        OnPropertyChanged(nameof(IsLightTheme));
        ThemeChanged?.Invoke(_config.Theme);
    }

    public void ToggleSidebar() => IsSidebarMode = !IsSidebarMode;
    public void SetSidebarMode(bool sidebar) => IsSidebarMode = sidebar;

    public DrawOutcome? PrepareNextDraw()
    {
        try
        {
            var outcome = DrawEngine.Draw(_config);
            _pending = outcome;
            IsBusy = true;
            Status = outcome.Warnings.Count == 0
                ? "抽取完成 · 结果已确定"
                : "抽取完成 · " + string.Join(" ", outcome.Warnings);
            return outcome;
        }
        catch (DrawException ex)
        {
            Status = ex.Message;
            ScriptStatus = ex.Message;
            ScriptStatusIsError = true;
            IsBusy = false;
            return null;
        }
    }

    private void StartDraw()
    {
        if (IsBusy) return;
        try
        {
            var outcome = DrawEngine.Draw(_config);
            _pending = outcome;
            IsBusy = true;
            Status = outcome.Warnings.Count == 0
                ? "抽取完成 · 结果已确定"
                : "抽取完成 · " + string.Join(" ", outcome.Warnings);
            DrawRequested?.Invoke(outcome);
        }
        catch (DrawException ex)
        {
            Status = ex.Message;
            ScriptStatus = ex.Message;
            ScriptStatusIsError = true;
        }
    }

    /// <summary>由界面在动画结束后调用，确保 LastResult / RoundUsed 只在结果揭晓后更新。</summary>
    public void ApplyResult()
    {
        if (_pending is null) return;
        Results.Clear();
        HasResults = _pending.Ids.Count > 0;
        for (int i = 0; i < _pending.Ids.Count; i++)
            Results.Add(new ResultItem(_pending.Ids[i], i));

        OnPropertyChanged(nameof(ResultCardWidth));
        OnPropertyChanged(nameof(ResultCardHeight));
        OnPropertyChanged(nameof(ResultFontSize));

        _config.LastResult = _pending.Ids.ToList();
        LastResultItems.Clear();
        for (int i = 0; i < _config.LastResult.Count; i++)
            LastResultItems.Add(new ResultItem(_config.LastResult[i], i));

        if (_config.NoRepeatRound)
        {
            if (_pending.RoundReset)
                _config.RoundUsed.Clear();
            foreach (var id in _pending.Ids)
            {
                if (!_config.RoundUsed.Contains(id, StringComparer.Ordinal))
                    _config.RoundUsed.Add(id);
            }
        }

        if (Instant)
        {
            if (SoundEnabled) SoundService.PlayLand();
            if (SpeechEnabled) SoundService.SpeakResults(_pending.Ids);
        }

        _batchCount++;
        SyncScriptIfEnabled(save: false);
        Save();
        OnPropertyChanged(nameof(LastResultText));
        OnPropertyChanged(nameof(HasLastResults));
        OnPropertyChanged(nameof(BatchCountText));
        OnPropertyChanged(nameof(RoundStatusText));
        OnPropertyChanged(nameof(HasRoundUsed));
        IsBusy = false;
        ResultApplied?.Invoke();
    }

    public void CancelDraw()
    {
        IsBusy = false;
        Status = "已取消抽取";
    }

    private void NotifyPoolChanged()
    {
        _config.RoundUsed.RemoveAll(id => !_config.Pool.Contains(id, StringComparer.Ordinal));
        RefreshGroupOptions(saveIfFallback: false);
        OnPropertyChanged(nameof(PoolCountText));
        OnPropertyChanged(nameof(HasPool));
        OnPropertyChanged(nameof(RoundStatusText));
        OnPropertyChanged(nameof(HasRoundUsed));
    }

    private void AddStudent()
    {
        var id = NewStudent.Trim();
        if (id.Length == 0) { Status = "请输入学号"; return; }
        if (_config.Pool.Contains(id, StringComparer.Ordinal)) { Status = $"“{id}” 已在抽取池中"; return; }
        _config.Pool.Add(id);
        Students.Add(new StudentItem(id));
        NewStudent = "";
        NotifyPoolChanged();
        SyncScriptIfEnabled(save: false);
        Save();
        Status = $"已添加 {id}";
    }

    private void RemoveStudent(StudentItem? item)
    {
        if (item is null) return;
        _config.Pool.Remove(item.Id);
        Students.Remove(item);
        NotifyPoolChanged();
        SyncScriptIfEnabled(save: false);
        Save();
        Status = $"已移除 {item.Id}";
    }

    private void ResetPool()
    {
        _config.Pool = ScriptPresets.DefaultPool;
        _config.RoundUsed.Clear();
        Students.Clear();
        foreach (var id in _config.Pool) Students.Add(new StudentItem(id));
        NotifyPoolChanged();
        SyncScriptIfEnabled(save: false);
        Save();
        Status = "抽取池已恢复为 A1~A30、B1~B30";
    }

    private void ClearPool()
    {
        _config.Pool.Clear();
        _config.RoundUsed.Clear();
        Students.Clear();
        NotifyPoolChanged();
        SyncScriptIfEnabled(save: false);
        Save();
        Status = "抽取池已清空，请添加学号";
    }

    private void ImportStudents()
    {
        var parts = ImportText.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int added = 0, skipped = 0;
        foreach (var id in parts)
        {
            if (_config.Pool.Contains(id, StringComparer.Ordinal)) { skipped++; continue; }
            _config.Pool.Add(id);
            Students.Add(new StudentItem(id));
            added++;
        }
        ImportText = "";
        NotifyPoolChanged();
        SyncScriptIfEnabled(save: false);
        Save();
        Status = $"批量导入完成：新增 {added} 个，跳过重复 {skipped} 个";
    }

    private void ValidateScript()
    {
        try
        {
            CppScript.Compile(Script);
            ScriptStatus = "✓ 语法校验通过";
            ScriptStatusIsError = false;
        }
        catch (ScriptSyntaxException ex)
        {
            ScriptStatus = "✗ " + ex.Message;
            ScriptStatusIsError = true;
        }
    }

    private void ToggleTheme() => SetTheme(_config.Theme == "Light" ? "Dark" : "Light");

    private void CopyResults()
    {
        if (Results.Count == 0) { Status = "暂无可复制的结果"; return; }
        var text = string.Join("  ", Results.Select(x => x.Id));
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        _ = window?.Clipboard?.SetTextAsync(text);
        Status = "结果已复制到剪贴板";
    }

    private void ScheduleSave()
    {
        _saveDirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void FlushSave()
    {
        _saveTimer.Stop();
        if (_scriptSyncDirty)
        {
            _scriptSyncDirty = false;
            if (_autoSyncScript)
                SyncScriptWithSettings(save: false);
        }
        if (!_saveDirty) return;
        _saveDirty = false;
        SaveImmediate();
    }

    private void Save()
    {
        _saveTimer.Stop();
        _saveDirty = false;
        _scriptSyncDirty = false;
        SaveImmediate();
    }

    private void SaveImmediate()
    {
        try { _configService.Save(_config); }
        catch (Exception ex) { Status = "config.json 保存失败：" + ex.Message; }
    }
}
