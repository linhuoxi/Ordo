# Ordo 手册

Ordo 是独立维护的 Windows 10/11 桌面整理项目。它用盒子展示桌面文件，支持规则分类、映射目录、文本盒子和时钟、便签等小组件。整理预览与桌面内归类保留文件原路径。拖放到真实目录、从桌面外拖入普通盒子、投放到回收站都有可能触发实际文件操作。

## 阅读索引

先读仓库根目录的 [AGENTS.md](../AGENTS.md)。已读时从下表进入。以当前代码和验证脚本核对行为。

| 当前任务 | 先读 |
| --- | --- |
| 用 Ordo 整理桌面、加规则、恢复系统图标或管理设置 | [桌面管理](#桌面管理) |
| 理解 Windows 版的结构与数据流 | [Windows 架构](#windows-架构) |
| 评估 .NET 10 或 WPF | [运行时与界面框架迁移评估](#运行时与界面框架迁移评估) |
| 实现功能、修复问题或排查性能 | [代码入口](#代码入口)中对应的行，再查[开发与验证](#开发与验证) |
| 在任意智能体中开始一个任务 | 复制下面这一段并填写任务 |

## 统一提示词

```text
你是我的 Ordo 桌面管理与开发助手。任务：{填写目标、范围和期望结果}。

先读仓库根目录 AGENTS.md，再通过 docs/ordo-handbook.md 的阅读索引打开与任务相关的章节。通过文件名和符号定位相关代码，沿调用关系补读必要上下文。已有信息直接复用。若当前智能体无法访问仓库，请用户提供这两个文件和任务涉及的代码片段。

涉及桌面整理时，先看用户指定的桌面或目录范围和现有盒子、规则。优先复用现有盒子，用文件名、类型和路径制定少量规则，列出命中、例外和冲突。用 Ordo 的整理预览确认归类，再按授权范围应用。分组、映射和真实文件操作要分别判断。需要实际移动、复制或回收文件时，先核对源、目标、影响和当前授权。操作后抽查原路径或目标路径，说明如何撤回归类或切回 Windows 桌面。无法操作界面时，给出菜单步骤或可导入的模板，并注明待应用。

涉及开发时，从实际菜单、设置项或入口方法追到实现。优先复用已有数据结构、控件和文件操作接口，用最小改动覆盖正常入口。保留旧配置、文件路径和恢复行为。按改动选构建和验证，遵循 AGENTS.md 的 Git 约定。任务同时涉及使用和开发时，先核对现状，只为现有能力无法满足的要求改代码，再通过实际入口复验。

完成代码修改和相关验证后，先核对运行中 Ordo 的可执行文件路径。优先用 `Ordo.exe --exit` 让旧版保存设置并正常退出。若超时，结束已确认属于本项目的 Ordo 进程。旧进程退出后，在仓库根目录执行 `.\build.bat --no-run`，编译成功就打开新生成的 `build\Ordo.exe`，并核对进程路径和设置窗口。仅文档修改或用户明确要求跳过运行时，按任务范围执行。

最后简述完成了什么、涉及哪些盒子或文件、如何验证，以及仍需确认的事项。引用关键路径和符号即可。
```

## 桌面管理

| 要做的事 | Ordo 操作与结果 |
| --- | --- |
| 启动和退出 | 从已安装的快捷方式或 [仓库里的 Ordo.exe](../build/Ordo.exe) 启动。再次打开时，正在运行的实例会显示设置。正常退出使用托盘菜单的「退出 Ordo」。 |
| 预览桌面分类 | 从托盘打开设置中心，进入「整理」并打开整理预览。检查分类和勾选项，再应用。取消勾选的项目归入「未整理」。 |
| 给现有盒子加规则 | 在「整理」选目标盒子和文件名规则。带 `*` 或 `?` 的模式按通配符匹配，普通文本按文件名包含匹配，均忽略大小写。有效的手动归类优先，其次用首条命中规则，再按内置类别处理。 |
| 新建带规则的盒子 | 使用「整理」里的「导入模板…」。示例 [桌面截图.json](../examples/桌面截图.json) 包含 `version`、`kind`、`title` 和 `masks`。导入会保存盒子和规则。可在切换桌面视图前检查预览。 |
| 映射一个现有目录 | 在「整理」添加目录，或从盒子右键菜单创建映射盒子。盒子显示原目录内容，解除映射保留原目录和文件。拖入映射盒子可能复制或移动文件。 |
| 使用右键菜单 | 图标右键打开 Windows 文件菜单，标题栏右键打开盒子菜单。空白背景的鼠标操作交给桌面。「常规」可启用桌面「Ordo 桌面」二级菜单，Windows 11 从「显示更多选项」进入。 |
| 调整桌面显示 | 「外观」统一管理盒子主题和图标主题。悬停在文件盒子内时按住 Ctrl 滚动滚轮，可将图标放大到默认的 3.6 倍。较小的盒子按可用空间显示，拉大盒子后可显示保存的尺寸。「小组件」可切换时钟和便签。 |
| 调整归类或恢复图标 | 可在「整理」移除具体规则，或把项目拖到目标盒子的空白处来更改手动归类。把桌面文件拖到盒子外的桌面空白处，Ordo 会绘制独立图标并保留原文件路径。独立图标的打开方式跟随 Windows，右键使用系统文件菜单。从「整理」或托盘选择「切回 Windows 桌面」后，图标由 Explorer 显示。 |

配置存放在 `%APPDATA%\GlassDesk\settings.ini`，异常日志在同目录的 `error.log`。备份或迁移时可复制配置文件。恢复副本前先正常退出 Ordo，重启后检查布局、映射目录和规则。配置可能包含绝对路径，跨电脑恢复时核对路径是否有效。启用自动备份时，`Backup.Daily` 将配置备份到 `%APPDATA%\GlassDesk\backups`。相关实现见 [Settings.cs](../src/Settings.cs)、[Extras.cs](../src/Extras.cs) 和 [Program.cs](../src/Program.cs)。

## Windows 架构

Ordo 是单进程 C# WinForms 应用。`build.bat` 调用系统上的 .NET Framework 4.x `csc.exe`，把 `src/*.cs` 和资源编译为 `Ordo.exe`。配置文件声明 .NET Framework 4.5，Windows 构建实际使用当前系统安装的 Framework 程序集。图形主要通过 `System.Drawing` 和 Win32 分层窗口呈现。`GlassDesk` 仍用于源码命名空间、配置目录、资源和单实例标识，以保持兼容。 [build.bat](../build.bat) · [运行时配置](../assets/GlassDesk.exe.config)

```mermaid
flowchart LR
    Program[Program.Main] --> App[App / WinForms 消息循环]
    App --> Settings[Settings / settings.ini]
    App --> Organizer[Organizer / 文件清单和规则匹配]
    App --> Forms[SettingsForm / OrganizeForm]
    App --> Panels[FenceWindow / Widget]
    Panels --> Render[GlassWindow / GDI+ 绘制]
    App --> Native[Native / Explorer 和 Win32]
    Render --> Native
```

- **进程和界面**由 `Program.Main` 初始化单实例、DPI 和 WinForms，再进入 `App.Start` 与消息循环。`App` 维护托盘、窗口列表、定时器、目录监视和设置应用。盒子与小组件都继承 `GlassWindow`，设置中心使用共享 WinForms 控件。 [Program.cs](../src/Program.cs) · [App.cs](../src/App.cs) · [GlassWindow.cs](../src/GlassWindow.cs)
- **整理与刷新**共用 `App.Destination`。`MakeOrganize` 用它计算预览，`ApplyOrganize` 更新选择并调用 `SetDesktopView`。`Rebuild` 重新读取文件并更新盒子。用户桌面、公共桌面和已映射目录的监视事件经 `RescanSoon` 合并。 [App.cs](../src/App.cs) · [Fences.cs](../src/Fences.cs) · [Organize.cs](../src/Organize.cs)
- **绘制和状态**由 `FenceWindow.PaintContent` 和 `OrganizeForm.PaintAll` 绘制格子。盒子和实际预览窗口先显示占位图，再由 `FenceImages` 分批刷新。普通图标、缩略图与背景图、回收站状态使用独立队列。回收站图标先用已知状态绘制，后台查询确认有变化后再切换。`GlassWindow` 负责盒子帧与窗口呈现。`Settings.Load` 兼容旧配置，`Save` 先写临时文件，再替换或移入目标路径。连续的外观变动可复用 `App.SaveSettingsSoon`。 [Fences.cs](../src/Fences.cs) · [FenceImages.cs](../src/FenceImages.cs) · [Settings.cs](../src/Settings.cs)

## 运行时与界面框架迁移评估

**优先保留 WinForms，单独评估迁移到 .NET 10 LTS。** 临时用 .NET 10 SDK 和 `net10.0-windows` 编译现有源码时，构建停在亮度功能的 `System.Management` 引用和四个自定义控件属性的 `WFO1000` 序列化要求。正式迁移还要适配音乐组件及快捷设置使用的旧 WinRT 调用，验证 DPI、文件拖放、Explorer 图标恢复，以及调整测试和安装包。 [微软 WinForms 迁移指南](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/migration/) · [WFO1000](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/compiler-messages/wfo1000)

WPF 的 XAML、数据绑定、样式和模板适合复杂的设置界面。Ordo 的盒子和小组件共用 `GlassWindow`，依赖 GDI+、分层窗口、输入命中测试和原生拖放。换成 WPF 仍须处理 Explorer、Shell 与 Win32 互操作，并迁移或桥接现有绘制和输入。若以后确实要重做复杂设置页，可先用单页原型验证维护成本。 [GlassWindow.cs](../src/GlassWindow.cs) · [WPF 概述](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview/) · [WPF 与 Win32 互操作](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/wpf-and-win32-interoperation)

.NET 10 有机会改善托管计算和内存分配，Ordo 的首帧也取决于目录扫描、Shell 缩略图和绘制。先以同一布局、文件和 DPI 测冷启动、整理预览、拖动或切换盒子的首帧、空闲 CPU 与工作集，再判断收益。发布时评估 .NET Desktop Runtime 依赖或自包含包的体积，并核对目标 Windows 版本。 [发布模式](https://learn.microsoft.com/en-us/dotnet/core/deploying/) · [受支持的 Windows 版本](https://learn.microsoft.com/en-us/dotnet/core/install/windows)

## 代码入口

按表中的入口符号搜索。遇到大文件时先看入口、直接调用和对应的脚本断言，确认影响范围后再扩大阅读。

| 任务或现象 | 文件与优先搜索的符号 |
| --- | --- |
| 启动、单实例、托盘、退出 | [Program.cs](../src/Program.cs) `Main`、`AskRunningToExit`，再到 [App.cs](../src/App.cs) `Start`、`BuildTrayMenu`、`Exit` |
| 预览、匹配、规则优先级、模板 | [App.cs](../src/App.cs) `MakeOrganize`、`Destination`、`ApplyOrganize`。匹配在 [Fences.cs](../src/Fences.cs) `Organizer.Matches`、`CategoryOf`，预览交互在 [Organize.cs](../src/Organize.cs)，规则编辑在 [Search.cs](../src/Search.cs) `RuleDialog`，模板解析在 [FenceTemplate.cs](../src/FenceTemplate.cs) `Read` |
| 刷新、目录映射、盒子创建和解散 | [App.cs](../src/App.cs) `Rebuild`、`UpdateWatchers`、`GetFence`、`AddMappedFence`、`RemoveFence`，再到 [Fences.cs](../src/Fences.cs) `FenceWindow`、`Organizer.List`、`MakeFenceMenu` |
| 桌面内拖放、真实文件操作与回收 | [Fences.cs](../src/Fences.cs) `StartDrag`、`OnQueryContinueDrag`、`OnDragDrop`；[App.cs](../src/App.cs) `DropOnDesktop`、`TransferToDesktop`；[Native.cs](../src/Native.cs) `ShellTransfer`、`RecycleFile`。旧文件清理另看 [Cleanup.cs](../src/Cleanup.cs) `CleanupWatch`、`CleanupForm` |
| 拖动、缩放、折叠、锁定、标签切换 | [GlassWindow.cs](../src/GlassWindow.cs) 窗口移动、尺寸和输入处理，[Fences.cs](../src/Fences.cs) 盒子格子与图标缩放，[App.cs](../src/App.cs) `DragEnded`、`ApplyGroups`、`SwitchGroup`、`SavePosition` |
| 双击显隐、恢复 Windows 图标、桌面右键菜单 | [DeskTricks.cs](../src/DeskTricks.cs) `DesktopDoubleClick`，[App.cs](../src/App.cs) `ToggleClean`、`SetDesktopView`、`RunDesktopAction`，[DesktopMenu.cs](../src/DesktopMenu.cs) 注册 Explorer 二级菜单，[ShellItemMenu.cs](../src/ShellItemMenu.cs) 调用 Windows 文件菜单 |
| 盒子主题、图标、图片方向、重绘 | [SettingsForm.cs](../src/SettingsForm.cs) `PageAppearance`、[FenceStyle.cs](../src/FenceStyle.cs) `FenceStyle`、[App.cs](../src/App.cs) `UpdateFenceAppearance`、[Fences.cs](../src/Fences.cs) `PaintContent`、[FenceImages.cs](../src/FenceImages.cs) `Get`、`Complete`。共用帧与 Shell 缩略图再查 [GlassWindow.cs](../src/GlassWindow.cs)、[Native.cs](../src/Native.cs) |
| 设置中心、共享控件和文案 | [SettingsForm.cs](../src/SettingsForm.cs) `ShowPage` 与对应 `Page*`、[Controls.cs](../src/Controls.cs) `Palette`、`Segmented`、`ToggleSwitch`、`ValueSlider`、[Design.cs](../src/Design.cs) `Design`、[Lang.cs](../src/Lang.cs) `Lang.L`、[语言资源](../assets/lang/) |
| 配置兼容、布局和备份 | [Settings.cs](../src/Settings.cs) `Load`、`FirstRun`、`Apply`、`Save`，[App.cs](../src/App.cs) `SaveSettingsSoon`、`SwitchDisplayLayout`，再到 [Extras.cs](../src/Extras.cs) `Backup` |
| 时钟、便签及其他组件 | [App.cs](../src/App.cs) `CreateWidgets`、`WantsShown`、`SetWidgetShown`，[Widgets.cs](../src/Widgets.cs) `Widget`、`ClockWidget`、`NotesWidget`。其他组件可用 `rg -n 'class .*Widget' src` 查找 |
| 搜索启动器、更新和打包 | [Launcher.cs](../src/Launcher.cs) `LauncherForm`，[App.cs](../src/App.cs) `MakeLauncher`、`DefaultRepo`，[Updater.cs](../src/Updater.cs) `Updater`，[WhatsNew.cs](../src/WhatsNew.cs)，以及 [build.bat](../build.bat) 和 [安装包定义](../installer/GlassDesk.wxs) |

## 开发与验证

1. 从用户实际触发的菜单、设置回调或输入事件追到负责它的方法。先查现有方法能否扩展。例如分类复用 `Destination`，文件操作复用 `Native.ShellTransfer`，设置控件复用 `Controls.cs` 的控件。共享行为有明确的复用需求时再考虑抽取逻辑。
2. 修改现有配置时一起检查默认值、`Settings.Apply` 和 `Settings.Save`。改渲染时检查是否只需重绘目标窗口。改文件操作时检查路径保留、取消和失败后的状态。
3. 在当前分支查看 `git status --short` 或 GitHub Desktop 的 Changes，核对任务涉及的文件。按 [AGENTS.md](../AGENTS.md) 处理分支、提交和推送。改动改变入口、行为或验证方式时，补改本手册的对应行。

在仓库根目录的 Windows PowerShell 中运行构建。两个参数的顺序由脚本决定。产物位于 `build\staging\Ordo.exe`，构建完成后不会启动应用。仓库提供 `build\Ordo.exe` 及其配置，`build\staging` 用于本地构建验证。 [build.bat](../build.bat)

```powershell
.\build.bat --no-run --stage
# 示例。其他任务按下表选择脚本
powershell.exe -NoProfile -File .\tests\WindowsFoundation.ps1 -Staged
```

| 改动范围 | Windows PowerShell 脚本 |
| --- | --- |
| 首次运行、模板和规则、桌面恢复、设置兼容及盒子基础交互 | [WindowsFoundation.ps1](../tests/WindowsFoundation.ps1) |
| 移动、边缘缩放、锁定、双击显隐后的窗口帧复用 | [PanelMovement.ps1](../tests/PanelMovement.ps1) |
| Ctrl 滚轮、首帧、缩放边界及持久化 | [FenceIconZoom.ps1](../tests/FenceIconZoom.ps1) |
| 透明度与阴影、缩略图异步加载、比例和方向、背景图缓存 | [FenceRendering.ps1](../tests/FenceRendering.ps1) |
| 整理性能基线，用 `-Count` 固定样本数量，`-VerifyAsync` 验证预览首帧和后台图标加载 | [OrganizerPerformance.ps1](../tests/OrganizerPerformance.ps1) |

界面任务可用 `Ordo.exe --preview <输出目录> [light]`、`--preview-forms` 或 `--preview-settings` 导出画面。这些入口与脚本使用 `App.StartPreview`。Explorer 恢复、不同 DPI 或长时间空闲等改动，按任务在实际 Windows 桌面验证，并分开记录脚本结果与实测结果。 [Program.cs](../src/Program.cs) · [AGENTS.md](../AGENTS.md)
