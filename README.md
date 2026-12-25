# TaskbarHost

面向 Windows 11 x64 主屏横向任务栏。直接运行 **bin\TaskbarHost.exe**。默认显示鼠标图标和电量百分比，电量 ≤20% 时百分比变红，图标保持主题色，保留 Windows 系统时钟。单会话只运行一个实例。退出后会结束正在运行的插件并清理本次缓存。无需管理员权限，无自启或系统设置修改。

## 插件管理

左键点击任务栏上的插件显示区域即可打开管理面板。没有插件、全部禁用或整组组件放不下时，点击三格加号图标。悬停时显示“点击打开菜单”。程序不显示系统托盘图标。如果任务栏空间不足以显示入口，再次运行 `TaskbarHost.exe` 也可打开面板。

- 点击右侧开关启用或禁用插件。拖动左侧六点手柄或插件名称调整显示顺序，列表较长时可用滚轮滚动。
- 选择“打开插件目录”管理 `bin/plugins` 中的 EXE。插件增删后面板自动更新。
- 点击其他窗口或按 Esc 收起面板。选择“退出程序”结束宿主及正在运行的插件。
- 禁用名单和顺序分别保存在 `bin/disabled.txt` 和 `bin/order.txt`，需要目录写权限。新插件排在已排序的插件之后。

## 检查更新

插件只在点击管理面板右上角的“检查插件更新”后检查并安装更新。本地开发构建、主分支构建和手动触发的测试包默认关闭主程序自动更新。推送正式版本标签时，GitHub Actions 使用 ``build.ps1 -Release`` 构建，默认开启自动更新。仅指定 ``-Version`` 不会开启自动更新。开启后主程序在启动约 10 秒后检查，此后每 6 小时检查一次。关闭主程序的“自动”开关后仍可点击该行的“检查更新”。检查结果显示在面板中，错误详情写入 `host.log`。使用 `--trace` 时暂停更新。

- 主程序只从 `niuji/TaskbarHost` 的正式版下载单独的 `TaskbarHost-v版本-win-x64.exe`。更新只替换 `TaskbarHost.exe`，面板打开时等到收起再重启。上一版保存在 `TaskbarHost.exe.previous`。启动失败或新版在 5 秒内异常退出时尝试恢复上一版。
- 插件按各自的来源检查，包括已停用的插件。更新只替换对应的 EXE，由宿主热加载，不改变开关和顺序。没有来源配置的插件不参与更新。主程序自动更新的关闭状态记录在程序目录中的 `host-update.off`。
- 只检查公开 GitHub 仓库最近 100 个发布中的正式版本，跳过草稿和预发布。下载前后会核对 GitHub 资产的 SHA-256 摘要和 EXE 的文件版本。只有更高的版本才会安装。请只配置可信发布者的仓库。

### 插件更新来源

在插件 EXE 旁放置同名的 `.update.json`。例如 `plugins/Mouse.update.json` 的内容如下。

```json
{"repository":"niuji/TaskbarHost","tagPrefix":"mouse-v","asset":"Mouse.exe"}
```

这会匹配 `mouse-v1.0.1` 等标签中的 `Mouse.exe`。其他插件可使用自己的 `owner/repo`、标签前缀（例如 `v`）和资产名（例如 `Clock-{version}.exe`，其中 `{version}` 替换为不带前缀的版本号）。资产必须是单文件 EXE，最大 16 MiB，Windows 文件版本须为标签中的三段版本号加 `.0`。删除该插件的来源配置即可让它退出批量更新检查。

## 构建和验证

在工程目录的 PowerShell 中运行，先退出正在运行的宿主。使用 Windows 自带 .NET Framework 4.8 x64 编译器、WinForms 和 WPF UI Automation，无 NuGet 依赖。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\bin\plugins\Mouse.exe diag
.\bin\TaskbarHost.exe
```

只分发或移动整个 bin 目录即可使用。默认构建只生成宿主和 Mouse.exe，plugins/Clock/Clock.cs 仅保留为示例源码。诊断参数 diag 将报告长度、响应头和第 20 索引字节写入标准错误。普通日志 bin\host.log 记录加载、替换、移除与故障，超过约 500 KB 时重置。使用参数 `--trace 30` 运行宿主会额外记录组件文本和物理坐标，并于约 30 秒后自动退出，注意文本可能含敏感信息。

## 自动构建和发布

推送到 `main` 或在 [GitHub Actions](https://github.com/niuji/TaskbarHost/actions/workflows/release.yml) 手动运行 Build and release，会编译 Windows x64 版本并校验压缩包。可以在运行页面下载 `windows-x64` 构建产物。

正式发布时，确认目标提交的构建通过，再为该提交推送新的版本标签。例如在待发布的提交上运行以下命令。

```powershell
git tag v2.1.0
git push origin v2.1.0
```

推送 `v2.1.0` 等主程序标签时，工作流把标签版本写入宿主，发布首次安装 ZIP、独立宿主 EXE 和校验文件。主程序更新不使用 ZIP。

鼠标插件由单独的工作流发布。推送 `mouse-v1.0.1` 等标签时只发布 `Mouse.exe` 与 `Mouse.update.json`，不改变主程序的最新版本。两个工作流各用独立的版本号。未指定版本的本地构建默认使用宿主 2.0.0、鼠标 1.0.0。旧版宿主需要先手动升级至支持自动更新的版本。

## 插件契约和热加载

每个插件的源码独立放在 `plugins/<插件名>/` 下。也可以在其他项目中开发，编译后将单文件 EXE 直接放入 `bin/plugins/` 顶层。

- 仅放入你信任的单文件 Windows 控制台 EXE（最大 16 MiB）。名称即标识，不区分大小写。插件使用当前用户权限运行，进程隔离不提供权限沙箱。禁止创建子进程、弹窗、等待交互或依赖同目录文件。宿主从临时目录中的随机名称副本执行，不传参数。
- 每次采样启动一次进程，标准输出只接受一行 UTF-8 JSON 对象，连同换行最多 65536 个 UTF-16 代码单元。插件需在 3 秒内以退出码 0 结束，诊断信息请写入标准错误。默认约每秒刷新。纯文本、JSON 字符串、数组或多个对象均视为失败，宿主显示插件名和问号，约 10 秒后重试。退出、替换、停用、卸载时宿主可直接结束该进程。
- 每秒扫描 bin\plugins 顶层，连续两次读到相同 SHA-256 才应用新增或替换，内容不变不重复加载。写入锁定时等待，删除后下一次扫描卸载。推荐先写 .tmp 再改名为 .exe，避免无锁分段写入停顿超过扫描周期被误认为已完成。无效替换会显示故障，修正文件即可恢复。不保留上个版本。大量或很大的文件会增加扫描开销。
- 最小输出示例为 `{"text":"Hello"}`。旧插件需要改为输出 JSON 并重新编译。可将 `plugins/Clock/Clock.cs` 复制为 `Hello.cs`，把输出改成 `Console.WriteLine("{\"text\":\"Hello\"}");`，在 PowerShell 中执行下列命令。无需重编或重启宿主。

```powershell
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /out:bin\plugins\Hello.exe Hello.cs
```

### JSON 显示协议

每次输出完整的显示状态。字段名区分大小写。下面是鼠标插件在低电量时输出的一行 JSON。高于 20% 时，插件省略两个颜色字段，电量文字随系统主题变化。读取失败时输出问号和相应提示。

```json
{"icon":"mouse","text":"18%","color":"#B7181F","darkColor":"#FF7272","refresh":30,"tooltip":{"title":"无线鼠标","text":"剩余电量 18%","icon":"battery","iconColor":"#B7181F","darkIconColor":"#FF7272","color":"#B7181F","darkColor":"#FF7272"}}
```

也可以组合多段文字和进度条。

```json
{"icon":"cpu","segments":[{"text":"CPU "},{"text":"42%","color":"#3988DD","bold":true}],"progress":42,"tooltip":{"text":"处理器使用率"},"refresh":2}
```

| 字段 | 规则 |
| --- | --- |
| `icon` | 内置 `mouse`、`cpu`、`battery` 跟随系统主题。也可传入内嵌 PNG 或 SVG。 |
| `text`、`bold` | 主文本和是否加粗。文本与后续分段合计最多 96 个 UTF-16 代码单元。 |
| `color`、`darkColor` | `#RRGGBB` 格式，用于文本和进度条填充。深色主题优先使用 `darkColor`，缺省使用 `color`，均未设置时跟随系统。 |
| `segments` | 最多 16 段，依次拼接在主文本后。每段必须有 `text`，可以单独设置 `color`、`darkColor` 和 `bold`。 |
| `progress` | 0 到 100 的数值，显示在文字右侧。 |
| `tooltip` | 可选的悬停提示对象。旧版字符串需改为 `{"text":"提示内容"}`。省略整个字段可关闭提示。 |
| `refresh` | 采样完成后等待的秒数，范围 0.25 到 86400。宿主每约 250 毫秒检查一次。 |

#### 悬停提示

插件独立设置提示内容和颜色。宿主统一管理字体、圆角、间距、换行和位置。提示框不拦截点击。

| tooltip 字段 | 规则 |
| --- | --- |
| `text`、`title` | 正文必填，标题可选。分别最多 200 和 60 个 UTF-16 代码单元，均不含控制字符。 |
| `icon` | 支持与任务栏相同的内置图标、PNG 和 SVG。省略时沿用任务栏图标。 |
| `iconColor`、`darkIconColor` | 内置图标颜色和背景圆底的基色。自定义图片保留原色。默认使用主题蓝。 |
| `color`、`darkColor` | 正文颜色，默认使用系统主题前景色。标题跟随主题。 |

颜色均为 `#RRGGBB`。深色主题优先使用对应的深色字段，缺省时使用通用字段。鼠标插件在正常、低电量、无法读取时分别使用蓝色鼠标、红色电池和琥珀色鼠标图标。

#### 自定义图标

任务栏至少提供图标、文字、文字分段或进度条中的一项。自定义图标可使用 `data:image/png;base64,...`（宽高各不超过 512 像素）、`data:image/svg+xml;base64,...` 或直接传入 SVG 字符串。图片按正方形显示，建议使用透明背景。

```json
{"icon":"<svg viewBox='0 0 24 24'><circle cx='12' cy='12' r='10' fill='#22AA66'/></svg>","text":"在线"}
```

SVG 仅支持根元素的 `viewBox`（默认 `0 0 24 24`）和最多 64 个直接子元素 `path`、`circle`、`rect`。在各图形上使用 `fill`、`stroke`（六位十六进制颜色或 `none`）和 `stroke-width`。不支持分组、样式表、变换、脚本或外部资源。

运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test` 可构建并检查协议、配色、图标、布局和悬停区域。测试无需连接鼠标。

## 设备和定位

plugins/Mouse/Mouse.cs 仅匹配 HID 362D:D107 MI_01 Col02、usage FFC1:1、输入输出均为 64 字节。只发 B3 06 加 62 个零，等完整 B4 06，取包含报告 ID 的数组第 20 索引低七位。最高位未解释。超过 100、找不到设备、读取失败或 1.8 秒超时显示鼠标图标和问号。若接收器在鼠标离线时仍返回缓存的有效报告，现有协议无法区分。

参考 [Argus v0.9.1](https://github.com/Ray-lea/Argus/tree/v0.9.1/src-gpui/src/shell) 的 taskbar.rs 和 taskbar/parts.rs 所述分层子窗口及 UI Automation 思路。上游采用 GNU AGPL v3。本工程独立使用 C# 编写，未引入上游代码、资源或二进制。

宿主以 Per Monitor V2 感知 DPI，每约 250 ms 从后台重新寻找 Shell_TrayWnd，测量开始按钮、应用、托盘和其他可见元素，从通知区左边界向左寻找第一个可容纳整组的空隙，两侧各留至少 6 个逻辑像素。仅排除自身进程及已知框架容器，其他监控组件需在任务栏 UI Automation 树中提供有效矩形才能避让。使用 UpdateLayeredWindow 提交预乘透明度位图，绘制抗锯齿文字和鼠标图标，按系统明暗主题选择前景色，仅插件显示区域接收点击。分层子窗口随任务栏移动，Explorer 重建后按当前句柄重新挂接。位置不明、测量过期或三格加号图标也放不下时隐藏。布局突变时可能短暂滞后。仅支持能识别 StartButton 和通知区的标准主任务栏，不支持竖向、经典或副屏任务栏。

## 热加载测试

退出宿主后可执行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\smoke.ps1` 复测。脚本编译临时插件，在同一实例内增换删并打印日志，需人工核对输出。
