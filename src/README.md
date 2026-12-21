# 时点开发指南

[返回项目首页](../README.md) · [查看构建脚本](build.ps1) · [查看程序入口](App.cs)

时点使用 C# 和 WPF 编写。**生成 EXE** 由 [`build.ps1`](build.ps1) 调用 `csc.exe` 完成。**运行 EXE** 时，Windows 启动程序，由 .NET Framework 执行 [`Program.Main()`](App.cs)。**制作 ZIP** 是编译完成后可选的分发步骤。

## 1. 从源码生成并运行 EXE

在 64 位 Windows 的 PowerShell 中操作。当前脚本使用 .NET Framework 4.x 自带的编译器和 WPF 类库，所有依赖都来自本机。无需 Visual Studio、NuGet 还原或额外的 .NET SDK。

如果旧版正在运行，请先右键托盘图标，选择「退出时点」。按 `Esc` 只会锁定窗口，进程仍会占用原来的 EXE。

**从项目根目录执行**，也就是能看见 `src` 文件夹的目录。

```powershell
.\src\build.ps1
.\时点.exe
```

**如果已经进入 `src` 目录**，用下面这组命令即可。

```powershell
.\build.ps1
..\时点.exe
```

两种写法任选一组。脚本通过 `$PSScriptRoot` 定位源码，输出始终在 `src` 的上一级目录。修改源码后需要重新编译，已生成的 EXE 才会包含改动。

## 2. 构建脚本具体做了什么

如果熟悉 Java，可以把 `build.ps1` 理解为项目的构建入口，把 `csc.exe` 类比成 `javac`。本项目中，C# 编译器一次调用就能把多个源文件编译到同一个可执行程序集里。项目直接列出了文件和依赖，所以从构建脚本就能看清完整流程。

```text
App.cs  Version.cs  Startup.cs  Editor.cs  Overlay.cs  Dialogs.cs  Theme.cs  Model.cs
            Voice.cs   Models.cs   Planning.cs   Audio.cs   Hotkeys.cs
                       │
                       ▼
app.ico ────────► csc.exe ◄──────── app.manifest
                       │
                       ▼
                   时点.exe
```

1. 脚本在 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319` 查找编译器，并从其 `WPF` 子目录引用桌面类库。
2. 脚本用 `System.Drawing` 绘制五种尺寸的图标并生成 `app.ico`。每次构建都会重新生成，因此要修改图标应修改脚本中的绘图代码。
3. 脚本把编译选项、引用和十一个源文件名放进 `$options`，再通过 PowerShell 的 `@options` 将它们展开成命令行参数。新增 `.cs` 文件时，记得把文件名加入这个列表。语音和模型功能还引用了 System.Net.Http、System.Web.Extensions、System.Security。建议使用 .NET Framework 4.8 或以上。
4. 正式构建最终执行下面这行。脚本中的 `$target` 等于 `时点.exe`，当前工作目录是 `src`。

```powershell
& "$fx\csc.exe" '/target:winexe' "/out:..\$target" @options
```

这行代码依赖脚本前面定义的变量。实际构建时运行完整脚本即可。

| 参数 | 在时点中的作用 |
| --- | --- |
| `/target:winexe` | 生成 Windows 图形程序，启动时不额外打开控制台 |
| `/out:..\时点.exe` | 指定输出文件名和位置 |
| `/r:...` | 引用 WPF、Windows Forms 等程序集，供代码使用其中的类型 |
| `/win32icon:app.ico` | 把程序图标嵌入 EXE |
| `/win32manifest:app.manifest` | 嵌入[应用清单](app.manifest)，声明 DPI 感知方式及运行权限等信息 |
| `/codepage:65001`、`/optimize+` | 按 UTF-8 读取源码并启用编译优化 |

更多参数说明见微软的 [C# 编译器输出选项](https://learn.microsoft.com/zh-cn/dotnet/csharp/language-reference/compiler-options/output)。

## 3. 双击 EXE 后，程序为什么一直在运行

可以把 Java 字节码与 JVM 的关系，类比为 .NET 中间语言与公共语言运行时（CLR）的关系。这里的 EXE 包含编译后的中间语言、元数据和应用资源。运行时，CLR 加载程序集，JIT 编译器按需将中间语言转换成机器码。程序使用电脑上的 .NET Framework 和 WPF，这也是只需分发一个小 EXE 的原因。详见微软的[托管执行过程](https://learn.microsoft.com/zh-cn/dotnet/standard/managed-execution-process)。

从 [App.cs](App.cs) 的 `Program.Main()` 开始读，可以顺着下面的路径跟踪一次启动。

1. **检查是否已经启动。** 程序用命名互斥量 `Mutex` 判断当前 Windows 会话是否已有实例。如果有，新进程通过 `EventWaitHandle` 通知原进程打开编辑器，然后返回。这解释了为什么第二次双击 EXE 会进入编辑。
2. **初始化当天计划。** 首个实例创建 WPF 的 `Application`、数据存储对象 `Store` 和主控制器 `Controller`。控制器调用 `store.Load()` 和 `state.SelectDay(...)` 加载或创建当天的计划。
3. **创建桌面界面。** 控制器准备悬浮窗、编辑窗口、托盘图标、全局快捷键和定时器，调用 `Repaint()` 显示悬浮窗。
4. **等待用户操作。** `app.Run()` 启动 WPF 事件循环。窗口消息、快捷键和定时器回调交给界面线程处理。程序在等待事件期间仍然存活。
5. **退出并清理。** 程序使用 `OnExplicitShutdown`。关闭编辑器时，它会保存数据并回到悬浮窗。选择托盘里的「退出时点」时，`Quit()` 保存数据并调用 `Shutdown()`，随后释放托盘图标和快捷键。

### 登录时自动启动

[Startup.cs](Startup.cs) 使用当前用户的 HKCU\Software\Microsoft\Windows\CurrentVersion\Run，值名为 ShiDianTodo。托盘勾选后写入带双引号的程序绝对路径和 --startup 参数，取消时删除该值。默认不写入，勾选状态反映注册情况。Windows 任务管理器中的禁用设置仍然有效。

登录启动时，若已有实例，程序直接返回。手动启动第二个实例仍会打开编辑器。手动启动首个实例时，若已登记的旧文件不存在，会将路径更新到当前 EXE。测试使用独立临时注册表项，结束后清理。

### 切换全局快捷键

[App.cs](App.cs) 中的 `BindShortcuts()` 先释放原来的注册，再按「编辑、勾选、切换大小版」的顺序注册 `Alt` 加 `QWE` 或 `123`。语音操作使用 Alt+V 或 Alt+4，冲突时尝试另一组。配置项 `State.ShortcutKeys` 的默认值是 `QWE`，值为 `Off` 时释放全部全局快捷键。菜单和编辑器只显示注册成功的组合。托盘左键单击直接调用 `Edit()`，即使没有可用的全局快捷键也能打开编辑器。

[Hotkeys.cs](Hotkeys.cs) 通过 WPF 的 PreviewKeyDown 和 PreviewKeyUp 录入快捷键。按住修饰键时实时显示组合，主键按下后使用 KeyInterop.VirtualKeyFromKey 转成虚拟键码。Alt 组合从 SystemKey 获取主键。Controller.Customize 在对话框打开时释放时点的全局按键，取消后重新绑定原方案。State.CustomKeys 按编辑、完成、切换、语音顺序存储四个整数，高字节代表组合键，低字节代表 Windows 虚拟键码，0 表示停用。Risk() 标记 Shift 加字母或数字及部分常用 Ctrl 组合。Refresh() 根据当前组合重新生成黄色警示，修改后会清除确认状态。重复绑定和全局注册失败会用红色标记，禁止保存。保存时再次检查占用，注册失败时回滚。语音手势根据当前配置检查组合键释放。预设与自定义配置分开保存。

### 跟踪一次任务勾选

在编辑器里点任务左侧的圆圈，先看 [Editor.cs](Editor.cs) 的 `Toggle()`。它切换 `Entry.Done`，刷新界面，调用传入的保存回调。这个回调对应 [App.cs](App.cs) 的 `Changed()`，会标记数据有改动并把保存时间推迟约 350 毫秒。之后 `Tick()` 调用 `Flush()`，最终由 [Model.cs](Model.cs) 的 `Store.Save()` 写入 XML。按 `Esc` 锁定时也会立即尝试保存。

悬浮窗渲染可以从 [Overlay.cs](Overlay.cs) 的 `Render()` 看起，模板弹窗在 [Dialogs.cs](Dialogs.cs)，可复用控件和鼠标穿透设置在 [Theme.cs](Theme.cs)。

### 模板与任务统计

State.SystemPlans 提供三套系统模板，State.Plans 仅保存个人模板。AllPlans() 先返回个人模板。DefaultName 和 SystemDefault 区分同名来源，旧数据中同名的个人模板优先。删除默认模板时优先回退到剩余个人模板。

Slot.HasTask 判断去除时间范围后是否有文字，Slot.Completed 同时检查任务内容与勾选状态。编辑器以有任务的行数为分母。纯时段仍参与高亮与跨夜换日，旧版误勾的空时段不会计入完成数。

### 日历与跨夜计划

`State.Today` 是悬浮窗正在显示的日程，`Editor.Selected` 是编辑器正在操作的日期。两者可以不同。Editor.Navigate() 对早于当前日程的日期只读取 Days，缺失时显示临时空页。历史页禁止输入、勾选、应用模板和语音修改。`State.Preview()` 为未安排的未来日期生成临时模板，`Commit()` 在编辑或确认应用时才把它加入 `Days`。换日先判断前一天的跨夜时段是否结束，再选择提前保存的日程或默认模板。

### 从语音到工具调用

编辑器通过 Editor.VoiceShortcut() 同步更新语音按钮和问号悬停说明，显示实际注册成功的按键组合。

1. [Audio.cs](Audio.cs) 使用 Windows waveIn 录制 16 kHz、单声道、16 位 PCM，封装为 WAV。调用 [DeepSeek ASR](https://api-docs.deepseek.com/zh-cn/guides/asr/) 时，用 multipart/form-data 的 file 字段提交完整录音。应用限制为 119 秒。长按松手或轻按后单击即发送，Esc 或超时丢弃。
2. [Voice.cs](Voice.cs) 展示转写文本供校对。[Models.cs](Models.cs) 通过同一密钥调用 [DeepSeek Flash](https://api-docs.deepseek.com/)，模型 ID 固定为 deepseek-flash。通过 [账户接口](https://api-docs.deepseek.com/api/get-user-balance/) 验证后才保存密钥，验证成功后会话内缓存 5 分钟，认证失败则重新提示输入。
3. `Draft` 复制涉及的日期，先在副本上依次模拟最多 30 个操作。一旦出现无效时间、未知工具、含糊的匹配或其他错误，整批放弃。只有确认按钮调用 `Apply()`，不会执行模型返回的任意代码。
4. 未指定日期时，模型使用所选日补全 `date`。所有日期使用 `yyyy-MM-dd`。时间使用 `HH:mm`，`start` 与 `end` 同时提供或同时省略。`target` 在本地匹配唯一的原始标题、完整行或时段。模型无需读取用户的历史日程。

| 工具 | 必填字段 | 可选字段 |
| --- | --- | --- |
| `add_task` | date, title | start, end |
| `update_task` | date, target | title 或 start 与 end，至少一种修改 |
| `move_task` | date, target, to_date | start, end |
| `delete_task` | date, target | 无 |
| `set_completed` | date, target, completed（布尔值） | 无 |

例如在 JSON 兼容模式下，模型可以生成以下两条操作。日期仅作结构示例。

```json
[
  {"name":"add_task","arguments":{"date":"2027-01-03","start":"14:00","end":"15:00","title":"项目例会"}},
  {"name":"set_completed","arguments":{"date":"2027-01-03","target":"项目例会","completed":true}}
]
```

当前只接受 DeepSeek API Key。使用 Windows ProtectedData 按当前用户加密保存到 deepseek.dat。旧版其他服务的配置不会被自动读取。发布包不得包含个人密钥和日程数据。

## 4. 测试构建

在项目根目录运行以下命令。

```powershell
.\src\build.ps1 -Test
```

脚本会额外编译 [Tests.cs](Tests.cs)，使用 `/target:exe` 生成控制台程序 `src\Tests.exe`，并通过 `/main:ShiDian.Tests` 指定测试入口，然后自动运行。此命令不会更新正式版 `时点.exe`。

测试会短暂显示窗口，测试数据写在 `%TEMP%\ShiDian-Tests`。建议在解锁的 Windows 桌面上执行。如果测试用的底层窗口被遮挡，鼠标穿透检查会输出 `SKIP`。检查结果时同时查看 `PASS`、`SKIP` 和失败信息。

测试使用模拟 HTTP 响应检查上传格式、转写结果和 Flash 工具调用，不启用麦克风或使用真实 API 密钥。实际云端听写需要使用有权限和余额的账号另行验证。

## 5. 分发 EXE 与发布源码

在 PowerShell 7 中运行以下命令，脚本重新编译，读取 Version.cs 设置的产品版本，将程序、使用说明、MIT 许可证及隐私说明打包到 dist，同时生成 SHA-256 校验文件。

~~~powershell
.\src\package.ps1
~~~

GitHub Actions 在 Windows 上构建、测试并上传构建产物。正式发布时检查测试日志和压缩包，在 Releases 中附上 ZIP 及校验文件。发布标签应等于 v 加产品版本。

个人日程和模板存放在 `%LOCALAPPDATA%\ShiDianTodo\state.xml`，备份为 `state.xml.bak`。分享程序和提交源码时都无需包含这些文件。

## 6. 构建问题排查

| 现象 | 优先检查 |
| --- | --- |
| 无法写入输出文件 | 通过托盘退出正在运行的时点，再执行构建 |
| 找不到 `csc.exe` 或 WPF 类库 | 检查下方命令返回的路径是否存在。此脚本使用 64 位 .NET Framework 目录 |
| 找不到 `build.ps1` | 检查当前目录。根目录用 `.\src\build.ps1`，在 `src` 内用 `.\build.ps1` |
| 修改后双击仍然是旧界面 | 确认正式构建已成功，退出旧实例，并检查运行的是项目根目录新生成的 EXE |

```powershell
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
Test-Path -LiteralPath "$fx\csc.exe"
Test-Path -LiteralPath "$fx\WPF\PresentationFramework.dll"
```
