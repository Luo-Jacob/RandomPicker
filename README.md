# RandomPicker · 课堂随机抽取器

使用 **C# + .NET 10 + Avalonia 11** 打造的 Windows 课堂随机抽取（点名/抽人）桌面工具，针对**教室大屏与触屏电子白板**深度优化。

## 主要特性

- **单文件免安装**：发布为约 **19.86 MB** 的独立单文件 `RandomPicker.exe`（自包含 .NET 运行时，无需目标电脑安装任何环境，双击即用）。
- **触屏友好的现代双主题 UI**：深色 / 浅色双主题一键切换；超大主行动按钮（支持 `Space` 快捷键）、步进器与一键胶囊开关。
- **超窄侧边栏停靠模式（176px）**：可一键缩为右侧悬浮置顶边栏，不遮挡 PPT / 电子白板课件，随时展开或恢复原窗口。
- **窗口置顶**：支持将主窗口始终置顶于课件上方，状态自动保存。
- **全屏滚动揭晓 & 一键再抽**：
  - 每个学号独立滚轮减速定格并迸发粒子效果；按 `Esc`、`Space` 或点击屏幕可立即揭晓。
  - 支持「定格停留」模式：揭晓后保留全屏结果，底部提供 **「再抽一次」** 与 **「返回主界面」** 触控大按钮。
  - 结果文字包裹 `Viewbox` 自适应缩放，长姓名或长学号不会溢出截断。
- **丰富的抽取策略**：
  - 一次抽取 `1 ~ 10` 人，单次结果内部绝不重复。
  - **三段去重模式**：`不限` / `避上批`（不与上次重复）/ `本轮不重`（无放回轮询，显示本轮剩余人数，支持手动重置或抽完自动开启新一轮）。
  - **分组筛选**：自动识别学号前缀，支持 `全部名单`、`各组交替` 或指定单组抽取。
- **滚轮音效与语音播报**：内置轻量级合成滴答/定格提示音，并可选调用 Windows SAPI TTS 朗读抽中学号。
- **名单管理与实时伪 C++ 脚本**：
  - 默认提供 `A1~A30`、`B1~B30`（60 人），支持单条增删（`Enter` 快速添加）、批量导入、清空与恢复默认。
  - 内置伪 C++ 脚本解释器，支持脚本随当前人数、分组与去重设置**实时同步生成**，支持语法校验与三套预设模板。
- **配置持久化**：所有设置、抽取池、上次结果与本轮记录自动原子写入 exe 同目录 `config.json`。

## 下载与运行

前往 [GitHub Releases](https://github.com/Luo-Jacob/RandomPicker/releases) 下载 `RandomPicker.exe`，直接双击运行即可。

## 伪 C++ 脚本接口

| 函数 | 说明 |
| --- | --- |
| `rand()` | 返回 `0~32767` 随机整数 |
| `rand(a, b)` | 返回 `[a, b]` 区间随机整数 |
| `number()` | 获取本次抽取人数 |
| `poolSize()` | 当前候选池人数 |
| `poolAt(i)` | 获取候选池第 `i` 个学号（从 `0` 开始） |
| `output(id)` | 输出选中的学号 |
| `log(text)` | 记录一行调试日志 |

支持类型 `int / long / bool / double / string`、数组初始化与下标、`if / else`、`for / while / do...while`、`break / continue / return`、自定义函数与递归、三元运算符、复合赋值以及 `size() / substr() / at()` 等成员方法。

## 从源码构建与自检

需要安装 **.NET 10 SDK**：

```powershell
# 运行 18 项核心逻辑与脚本引擎自检
dotnet run --project tests/SelfTest/SelfTest.csproj

# 发布单文件裁剪压缩可执行程序到 publish/RandomPicker.exe
.\publish.cmd
```

## 目录结构

```text
src/RandomPicker/
  Assets/             应用图标 (app.ico)
  Models/             配置模型与实时同步脚本模板
  Services/           配置持久化、抽取引擎、音效播报、主题与动画
  Services/Script/    伪 C++ 词法/语法解析与解释器
  ViewModels/         主界面状态与命令
  Views/              主窗口（含侧边栏/关于弹窗）与全屏抽取窗口
tests/SelfTest/       核心逻辑与脚本引擎自检程序
publish.cmd           单文件发布脚本
```

## 关于与致谢

- 由 **A1** 使用 **Gemini 4 Neon** 辅助制作
- GitHub：[@Luo-Jacob](https://github.com/Luo-Jacob)

## 开源协议

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源。
