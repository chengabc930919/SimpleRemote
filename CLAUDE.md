# CLAUDE.md — SimpleRemote 项目核心信息

> 给后续接手的人（或 AI）看：**不踩坑、不改错地方**。
> 本文件已压缩整理；压缩前的完整历史版（含各轮排查全过程）备份在 **`CLAUDE.md.bak`**（74,797 B）。
> 所有源码/文档一律 **UTF-8 带 BOM**，详见 §5。

---

## 1. 项目定位与关键事实

轻量级、选项卡式 Windows 远程连接管理工具，支持 **RDP / SSH / Telnet**，另含 SFTP 文件传输。

| 项 | 值 |
|---|---|
| 仓库根目录 | `D:\codex\simpleremote\SimpleRemote` |
| 解决方案 | `MetroApp.sln`（3 个项目：MahApps.Metro / AutoUpdate / SimoleRemote） |
| 版本 | `1.2.0.0` |
| 交付形态 | **绿色单文件**（Costura 织入，当前 exe ≈ 3.44 MB / 3,450,368 B），零外部依赖 |

> **最容易改错的地方：磁盘目录名是 `SimoleRemote`（少了个 `p`），而命名空间/程序集名全是 `SimpleRemote`。**
> 这是既定事实。改目录名或项目名会同时破坏 `packages\` 相对路径、`Lib\` 嵌入资源路径、
> `SimpleRemote.Lib.{名}.dll.Compress` 查找逻辑与 `.sln` 引用。**禁止"顺手修正"。**

---

## 2. 技术与版本

| 项 | 值 |
|---|---|
| 语言 | C#（VS2019 BuildTools 内置 Roslyn，旧式 csproj 默认 LangVersion 7.3） |
| 目标框架 | .NET Framework **4.5**（`ToolsVersion=15.0`） |
| 输出 | `WinExe` / `AnyCPU` / `Prefer32Bit=false`（64 位进程 → 用 `putty64.dll`） |
| 构建器 | MSBuild **16.11.2.50704**，`C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\MSBuild\Current\Bin\MSBuild.exe` |
| `dotnet` CLI | **不存在，禁止使用** |
| 数据库 | LiteDB **4.1.4.0**（`SimoleRemote\Lib\LiteDB.dll`，加密库 `RemoteItems.db`） |
| UI | WPF + MahApps.Metro 1.6.0.0 + Dragablz + gong-wpf-dragdrop + NotifyIcon.Wpf + ToastNotifications（**全部源码内嵌，非 NuGet**） |
| 织入 | SimoleRemote：Costura 3.3.3 + Fody 4.2.1；AutoUpdate：Costura 3.3.2 + Fody 4.0.2（**版本不同，两者都要还原**） |

### 2.1 定制 PuTTY DLL（必须知道的三点）

| 项 | 说明 |
|---|---|
| 加载方式 | MemoryModule 从内存加载 `Lib\putty.dll.Compress` / `putty64.dll.Compress`（raw deflate），不落盘 |
| **导出函数只有 8 个** | `Putty_Init` / `Putty_Create` / `Putty_Show` / `Putty_Move` / `Putty_GetError` / `Putty_GetHwnd` / `Putty_Exit` / `Putty_SetCallback`。**没有**取文本、发文本、设置项之类的接口 |
| `Putty_Create` | 阻塞直到收到 `WM_QUIT`，必须在线程里调用 |
| `Putty_Show()` | "窗口真正挂到宿主上"的时刻。调用前 `WS_CHILD=False`、坐标是屏幕坐标；**任何尺寸贴合必须在 Show() 之后再做一次**（`SyncTerminalSize`） |
| `Putty.Settings` | 共 **13 个字段，顺序固定、只能末尾追加**（ABI 按偏移读）：`fontname, fontsize, curtype, linecodepage, backspaceisdelete, mouseisxterm, puttycolor(22×int), rxvthomeend, functionkeys, cjkambigwide, capslockcyr, crimplieslf, lfimpliescr` |

### 2.2 唯一允许的第三方依赖：SSH.NET

| 项 | 值 |
|---|---|
| 包 | **SSH.NET (Renci.SshNet) 2020.0.2** |
| 位置 | `packages\SSH.NET.2020.0.2\lib\net40\Renci.SshNet.dll` |
| 依赖 | net40 目标**零依赖**，804 KB |
| 为何锁这个版本 | 最后一个提供 `net40` 资产的版本；2023+ 只有 `net462`/`netstandard2.0`，与 v4.5 不匹配 |

### 2.3 数据库集合

`Directory`、`RemoteLink`、`Setting_rdp`、`Setting_ssh`、`Setting_telnet`、`SshHostKeys`、`PuttyColor`、**`ProxyServer`**（本轮新增）。

- 迁移机制：`_litedb.Engine.UserVersion`，当前 `1`。
- **给 `DbItemRemoteLink` 等文档加可空属性不需要迁移**（LiteDB 无模式）。
- **新增一个集合也不需要迁移**（首次写入自动创建）。

---

## 3. 构建与打包

```powershell
$msb     = 'C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$refRoot = (Resolve-Path 'packages\Microsoft.NETFramework.ReferenceAssemblies.net45.1.0.3\build').Path
& $msb 'MetroApp.sln' /t:Build /p:Configuration=Release /p:Platform="Any CPU" `
       "/p:TargetFrameworkRootPath=$refRoot" /v:minimal /nologo /m
```

产物：`SimoleRemote\bin\Release\SimpleRemote.exe`。

### 本机环境缺失项与绕过（**仅本机，不要写进项目文件**）

| 报错 | 绕过 |
|---|---|
| `MSB3644` 缺 v4.5 引用程序集 | 用 `/p:TargetFrameworkRootPath=<net45 包>\build`（包里版本 1.0.3） |
| 缺 `packages\Costura.Fody.*` / `Fody.*` | 从 nuget.org 拉 `.nupkg` 解压到 `packages\<Id>.<Version>\` |
| `MSB3091` 缺 `AxImp.exe` | **临时**把两个 `COMReference`（AxMSTSCLib / MSTSCLib）换成指向 `SimoleRemote\obj\interop\*.dll` 的 `<Reference>`，构建后**还原 csproj** |

> 标准做法（本项目一直用）：**先把 csproj 备份到 `$env:TEMP`，做临时替换，构建，再拷回备份**。
> **禁止 `git checkout --` 还原**——会连带撤掉自己新增的 `<Compile Include>`。
> 验证是否还原干净：csproj 里应有 2 处 `<COMReference`，且 `obj\interop` 出现 0 次。

---

## 4. 目录与关键文件

```
SimoleRemote/
├─ App.xaml(.cs) / MainWindow.xaml(.cs)   应用与主窗口（全局对话框/通知的 static 方法在这里）
├─ Container/
│  ├─ Home.xaml(.cs)             HamburgerMenu：Remote / Setting / About
│  ├─ Home_Remote.xaml(.cs)      连接树 + 右键菜单 + 拖拽 + 搜索 + 右侧设置面板
│  ├─ Home_Setting.xaml(.cs)     数据库密码 / 托盘 / 自启 / 数据目录 / 重置 / 常用本地目录(全局) / 全局代理服务器
│  ├─ Home_About.xaml(.cs)       关于页：功能一览 + vi 快捷键 + Linux 快捷键（内容在 Core/AboutContent.cs）
│  ├─ RemoteTabControl / RemoteWinControl     两种承载方式（约 200 行重复，未重构）
│  ├─ RemoteControl_rdp / _ssh / _telnet      各协议页面
│  ├─ RemoteControl_file.xaml(.cs)            SFTP 双栏文件传输页
│  ├─ InputDialog / ProxyDialog / MessageDialog / FullScreenWindow
│  └─ RemoteSetting/             SettingRdp / SettingSsh / SettingTelnet / SettingPutty / SettingControl
├─ Core/                         静态服务层（无 DI）
│  ├─ DatabaseServices.cs        LiteDB 打开/迁移/CRUD + 代理服务器 CRUD
│  ├─ RemoteItems.cs             树模型 CRUD、拖拽、复制粘贴、筛选、批量删除
│  ├─ UserSettings.cs / CommonServices.cs / CommonExtended.cs / UpdateServices.cs
│  ├─ PuttySessionConfig.cs      写应用专属 PuTTY 会话（保活配置，实测无效但保留）
│  ├─ TcpKeepAliveProxy.cs       ★本地 TCP 转发 + 逐 socket 保活
│  ├─ SshJumpTunnel.cs           ★SSH 跳板机隧道（ForwardedPortLocal）
│  ├─ ProxyServices.cs           解析某连接实际用哪台代理（"跟随默认"在这里）
│  ├─ TerminalCommandLibrary.cs  命令库（12 类 101 条，只供关于页）
│  ├─ ClipboardHelper.cs         ★剪贴板（纯 Win32，不用 WPF/OLE）
│  └─ AboutContent.cs            关于页文案（快捷键 + Linux 命令 + 功能）
├─ Modes/                        DbItemRemoteLink / DbItemSetting* / DbItemProxyServer / DbItemSettingLocal / BaseRemoteControl 等
├─ Native/                       Putty.cs（8 个委托）/ User32.cs / Gdi32.cs / Kernel32.cs
├─ Controls/                     内嵌第三方 + RemoteTreeViewItem
├─ Lib/                          预编译依赖与 raw-deflate 嵌入资源（**禁止改动**）
└─ dist/tools/                   诊断工具（见 §10，未纳入 git）
```

**嵌入资源命名契约**：`SimpleRemote.Lib.{程序集简单名}.dll.Compress`，由 `CommonServices.CurrentDomain_AssemblyResolve` 查载。

---

## 5. 编码与命名规范

### 5.1 编码（**最高优先级**）

- 所有 `.cs` / `.xaml` / `.csproj` / 文档：**UTF-8 带 BOM**。
- 原因：中文区域下 `csc` 遇无 BOM 源文件按 GB2312 解码，源码里的中文字面量全变乱码。
- **编辑工具会静默去掉 BOM**：每次改完必须回补并校验（用 `new UTF8Encoding(false,true)` 解码 + 统计 U+FFFD 应为 0）。
- `SimoleRemote\更新日志.log` 是 **UTF-16LE**，不是 UTF-8。

### 5.2 命名（与项目实际一致，勿套用其他风格）

| 类别 | 规范 | 例 |
|---|---|---|
| 文件 | PascalCase，与主类型同名 | `DatabaseServices.cs` |
| 同类型变体 | `_` 连接后缀 | `RemoteControl_ssh`、`Home_Remote` |
| 命名空间 | `SimpleRemote.<目录>` | `SimpleRemote.Core` |
| 方法/属性/类 | **PascalCase** | `GetRemoteTree()`、`KeepAliveSeconds` |
| 私有字段 | `_camelCase` | `_putty`、`_sftpLock` |
| 常量 | UPPER_SNAKE（选项型）/ PascalCase（普通） | `OPEN_TAB`、`SessionName` |
| 事件/委托 | `OnXxx` / `XxxEvent` | `OnConnected`、`ErrorEvent` |
| XAML `x:Name` | `PART_` = 模板部件；其余 `控件类型_PascalCase` | `PART_Noice`、`TextBox_Password` |
| 数据库集合 | 大写开头 或 `Setting_<协议>` | `RemoteLink`、`Setting_ssh` |
| 风格 | 4 空格、Allman 大括号、`using` 置顶、**中文注释** | 全项目一致 |

---

## 6. 绝对禁止

1. 去掉源文件 UTF-8 BOM，或存成 GBK/ANSI。
2. 改 `Lib\*.Compress` 字节或文件名；破坏 `SimpleRemote.Lib.{名}.dll.Compress` 契约。
3. 在 `Putty.Settings` / `PuttyColor` 结构体**中间**插入或重排字段。
4. "修正" `SimoleRemote` 目录名与 `SimpleRemote` 命名空间的不一致。
5. 改 LiteDB 集合名/字段名而不写迁移；改 `Resources\RemoteItems.db` 种子库。
6. 新增明文敏感数据落盘；把密码/私钥写进日志/异常/通知。
   （存量风险，勿扩散：SSH 私钥明文写 `%TEMP%<Id>`；`-pw <密码>` 拼进 PuTTY 命令行。）
7. 放宽更新校验（HTTP + XML 内 MD5 本身已是弱点，不得跳过比对）。
8. 在 UI 线程同步阻塞等 PuTTY 回调（`SecurityAlert_Event` 里的 `Thread.Sleep(15)` 忙等 + `Invoke` 有死锁窗口，**不要复制这种写法**）。
9. 引入 SSH.NET 之外的第三方依赖；用 `dotnet build`。
10. 把 `bin/` `obj/` `packages/` `dist/` 提交进版本库。
11. 把 COM→文件引用的临时绕过留在 csproj 里；用 `git checkout --` 还原 csproj。
12. 清理 `C:\ProgramData\SimpleRemote\`（用户既有生产数据）。
13. 在注册表留实验残留（PuTTY 会话在 `HKCU\Software\SimonTatham\PuTTY\Sessions`）。

---

## 7. 功能与实现约束（按模块）

### 7.1 连接树与批量选择

- 交互：`Ctrl+点击` 逐项、`Shift+点击` 区间、`Ctrl+A` 全选（可见项）、`Esc` 取消、`Delete` 删除。
- **点击取项必须用 `PreviewMouseDown` 且用 `handledEventsToo: true` 注册**。三层原因叠加：
  ① `TreeViewItem.OnMouseLeftButtonDown` 吞掉左键；② 拖拽行为 `dd:DragDrop` 在预览阶段干预并会 `e.Handled = true`；
  ③ 预览阶段 `InputHitTest`/`GetElementFromPoint` 不可靠。
  ```csharp
  PART_RemoteTree.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(TreeView_PreviewMouseDown), true);
  ```
  取节点从 `e.OriginalSource` 沿 `VisualTreeHelper.GetParent` 向上找（`FindTreeItem`）。
- `DeleteMany` 必须保留"去重 + 剔除祖先"逻辑；筛选视图下取真实父节点用 `FindModelParent`（**不是** `GetParentItem`）。
- 调用 `RemoteItems.Screening` 前必须先 `ClearBatchSelected()`。
- 右键菜单 `Header` 每次右键都要无条件重设，否则退出批量后文字残留。
- **不要动 `Home_Remote.xaml` 的 `Grid_Main` 行/列结构**（GridSplitter 无 `Grid.Column`、列宽与 `UserSettings.HomeRemoteTreeView_Width` 绑定）。加 UI 优先复用右键菜单。
- 已知遗留：单条删除在筛选视图下内存树不同步；树清空后右侧详情仍显示旧记录。

### 7.2 密码明文切换

- 用 `PasswordBox`（`MetroPasswordBox`）+ 隐藏 `TextBox_PasswordPlain` + 自制眼睛 `PART_ShowPassword`。
  **不要回退**到 `Win8MetroPasswordBox`（那个是按住才显示，且 PasswordBox 不支持 Ctrl+C）。
- 切换条目时调 `ResetPasswordDisplay()` 复位为密文，并先用 `_passwordDisplaySyncing` 抑制联动；
  启用私钥时（`CheckBox_PrivateKey_Click`）也要复位；`TextBox_LostFocus` 要同时处理明文框。

### 7.3 全局代理服务器（SSH 跳板机）

- 数据：`DbItemProxyServer`（Id/Name/Host/Port/UserName/Password/IsDefault），全局**最多一台默认**。
- 每个连接：`UseProxy`（默认 false）+ `ProxyId`。**`ProxyId` 为空 = 跟随全局默认**，
  连接时由 `ProxyServices.ResolveProxy()` **实时**解析当前默认那台——**不是**把当时的 Id/IP 记下来。
  指定的那台被删 → 自动退回"跟随默认"，不报错。
- 隧道实现：`SshJumpTunnel` = `SshClient` + `ForwardedPortLocal("127.0.0.1", 自选空闲端口, 目标host, 目标port)`
  （等价 `ssh -L`）。自己先用 `TcpListener(0)` 试绑拿端口，不依赖库对 0 端口的处理。
- **接入方式是"换上游"**：`TcpKeepAliveProxy` 一行没改，只把出站目标改成 `127.0.0.1:<隧道端口>`。
  终端与文件页共用同一条隧道（都只连本机回环）。
- 释放顺序：**先停转发器 → 再断隧道**。
- **跳板机连不上时直接报错，不静默直连**（否则用户以为走了跳板、实际直连，排查全错方向）。
  这与"转发器起不来就降级直连"不同：转发器只是增强，跳板机是用户明确要求的安全路径。
- **保活覆盖面（重要）**：本机→跳板机 用 `SshClient.KeepAliveInterval`（SSH 层，有效）；
  **跳板机→目标 由跳板机发起，拿不到 socket，无法设 TCP 保活**。UI 灰字 + 日志都要写明。
- 目前只支持密码认证（`SshJumpTunnel` 已留 `privateKey` 参数，接 UI 即可）。
- **RDP 与 Telnet 未接入代理**（只有 SSH 终端与文件传输）。

### 7.4 常用目录：远程跟服务器、本地是全局（**作用域别搞错**）

| | 远程常用目录 | 本地常用目录 |
|---|---|---|
| 存储 | `DbItemRemoteLink.RemoteDirs` | **全局** `DbItemSettingLocal.LocalDirs`（集合 `Setting_local`，Id 固定 `default`） |
| 配置位置 | **服务器设置面板**（每台一份） | **设置页**（全局一份，与服务器无关） |
| 添加方式 | `InputDialog` 手打，校验 `/` 开头或 `~` | `FolderBrowserDialog` 或手打路径，校验目录存在 |

- **`~` 是远程的特殊值** = 登录用户家目录，连上后解析成 `_homeDir`；远程列表为空时自动写入 `~` 并入库。
- 文件页本地/远程路径都是**可编辑 `ComboBox`**（本地另有「浏览」按钮弹文件夹对话框）。
- **可选下拉框必须同时接两条事件**：`KeyDown`(回车) 处理手输，`SelectionChanged` 处理"选中即切换"。
  只用 KeyDown 会导致"选了还得按回车"。
- **程序化赋值会反向触发 `SelectionChanged`**：所有设置 `ItemsSource`/`Text` 的地方都要用
  `_pathComboSyncing` 包住（`try/finally`），事件处理第一行 `if (_pathComboSyncing) return;`，
  再加"选中项 == 当前路径就跳过"，否则会重复刷新甚至自激。

### 7.4.1 文件页快捷键与多选

- 两个列表都挂 `KeyDown="List_Files_KeyDown"`：**F2 重命名（仅单选）**、**Delete 删除（单选/多选）**、**F5 刷新**。
- `Ctrl+点击` / `Shift+点击` 多选由 `SelectionMode="Extended"` 原生支持，**不要自己写选择逻辑**。
- 多选后可用：上传、下载、添加到队列、复制完整路径、删除、**批量改权限/属主**、**批量编辑**。
- **重命名按需求只支持单选**，不做批量。
- 批量编辑：选中的**必须全是文件**（含目录则整体禁用/拒绝）；逐个下载→打开→各自独立进入自动上传监控。
- 批量 chmod：弹一次对话框，对每个目标依次 `ChangePermissions`；属主对每个目标执行一次 `chown`；
  日志统计"成功 N 项，失败 M 项"。菜单可用性用 `canEdit`（不再限制 `count == 1`）。
- `RemoteChmod_Click` / `RemoteEdit_Click` 现在都是**批量入口**，单文件只是 count==1 的特例，
  改动时不要退回 `GetSingle`。

### 7.5 终端保活转发（TcpKeepAliveProxy）

```
PuTTY / SftpClient → 127.0.0.1:<转发器端口> → TcpKeepAliveProxy → 真实服务器
                                                      ↑ 出站 socket 由程序持有，SIO_KEEPALIVE_VALS 15 秒
```
- SSH 终端与文件页都走它；文件页还额外设 `SftpClient.KeepAliveInterval`（SSH 层，两层叠加）。
- 转发器整个页面生命周期**只建一个**；`Release()` 最后释放。
- 失败降级：转发器起不来 → 退回直连，**不能让连接本身失败**。
- `RemoteControl_ssh` 里 `MapHostKey()` 把 `127.0.0.1:<端口>` 还原成真实服务器，主机密钥仍按服务器记录。
- **telnet 页面仍未接入**（遗留）。

### 7.6 终端右键菜单 —— **已整体移除**（不要再加回来）

> 背景：曾经做过"终端右键菜单（复制 / 添加到复制列表 / 粘贴 / 从复制列表粘贴 / 常用命令）"，
> 因多次实机故障（剪贴板 `CLIPBRD_E_CANT_OPEN`、右键重复粘贴、复制拿不到焦点）经用户要求**全部删除**。
> 终端现在右键行为 = **PuTTY 原生行为**，本程序不再子类化终端窗口。

- 已删除（本次清理）：`Core/PuttyTerminalMenu.cs`、`Native/InputApi.cs` 两个文件，以及 csproj 条目。
- 已删除挂载：`RemoteControl_ssh` / `RemoteControl_telnet` 里的 `_terminalMenu` 字段、
  `AttachTerminalMenu()` 方法及其调用、`Release()` 里的 Dispose。
- `Core/TerminalCommandLibrary.cs` **保留**，只供关于页的「Linux 常用命令」使用；
  终端里不再有任何命令列表。
- **不要再尝试"接管终端右键"**。根因是不能回避的：
  · PuTTY 默认**右键 = 粘贴**，且在 `WM_RBUTTONDOWN` 时处理，子类化必须四个消息全吞才不出乱子；
  · 定制 PuTTY DLL **只有 8 个导出**，没有任何文本读写接口，复制/粘贴只能模拟它自己的快捷键；
  · 模拟按键需要焦点，而 WPF 菜单关闭后焦点回不到跨线程子窗口，`SetFocus` 跨线程必失败；
  · 唯一能强行解决的 `AttachThreadInput` **永久禁止使用**（会焊死输入队列，见 §14 第 15 条）。
  ⇒ 结论：这条路在本项目结构下**性价比为负**，功能收益远小于稳定性代价。

- 仍然有效的历史教训（别的模块也可能踩）：
  · `Clipboard.SetDataObject` 抛异常 ≠ 没写成功 → 见 §7.6.1；
  · 延迟/异步回调必须检查 `_disposed` 与 `IsWindow(hwnd)`，否则会"页面已关还在动窗口"；
  · 子类化时**按下/抬起必须成对拦截**，只拦一半等于把另一半送给原控件。

### 7.6.1 剪贴板：只用 Win32，不用 WPF/OLE

- 统一入口 `Core/ClipboardHelper.cs`，内部**直接调 Win32**：
  `OpenClipboard(NULL)` → `EmptyClipboard()` → `SetClipboardData(CF_UNICODETEXT, hMem)` → `CloseClipboard()`。
- **禁止**再用 `Clipboard.SetText` / `SetDataObject`：它们走 OLE，剪贴板被别的程序占着时会抛
  `COMException 0x800401D0 (CLIPBRD_E_CANT_OPEN)`，既慢又难看（本项目被这个坑折磨了两轮）。
- 写入策略（用户明确要求）：**有界重试 10×15ms（上限约 150ms），失败也不报错**，
  只写一行 Debug 日志；调用方**不得**把失败弹成错误提示。
- 内存规则：`SetClipboardData` 成功后 `HGLOBAL` 归系统所有，**严禁**再 `GlobalFree`；失败路径才释放。

### 7.6.2 标签页右键菜单（关闭其他 / 关闭全部 / 打开文件管理）

- **`TabItem.ContextMenu` 在 Dragablz 上不生效**（踩过）：标签头是由 `DragablzItem` 的模板渲染的，
  `TabItem` 本体不在视觉树上，WPF 沿视觉树往上找 `ContextMenu` 找不到 → 右键毫无反应。
- **正确做法**：`MainWindow.xaml` 里给 `MainTabControl` 挂
  `PreviewMouseRightButtonDown="MainTabControl_PreviewMouseRightButtonDown"`，
  在处理函数里从 `e.OriginalSource` 反查标签（`FindRemoteTabItem`），再手动弹菜单：
  ```csharp
  menu.PlacementTarget = MainTabControl;
  menu.Placement = PlacementMode.MousePoint;
  menu.IsOpen = true;
  e.Handled = true;
  ```
  `FindRemoteTabItem` 三条兜底：视觉树上找 `RemoteTabItem` → `DragablzItem.DataContext/Content`
  → 用 `ItemContainerGenerator.ContainerFromItem` / `item.Content` 反查。**查不到就不拦**（别干扰主页标签）。
- **一个标签一个菜单实例**（`BuildTabContextMenu(tabItem)` 每次新建），用闭包捕获自己，
  不做"共享菜单判断当前标签"。
- 标签需要记住服务器：`RemoteTabItem.LinkSettings / ItemSetting / IsFileTransfer`，
  由 `RemoteTabControl.Open` 在 `AddTabItem` 之后**回填**（建菜单时不读，点击时才读，所以顺序安全）。
- **可用状态必须在 `ContextMenu.Opened` 时重新计算**（标签数量、类型、是否已是文件页都会变），
  不可用时同时设 `ToolTip` 说明原因。
- 「打开文件管理」只对 **SSH** 且**当前不是文件页**的标签可用；
  走 `new RemoteTabControl().Open(link, setting, true, RemoteOpenKind.FileTransfer)`，
  与连接树右键打开文件页同一条路径。
- **关闭标签必须先收集再删**（活集合不能边遍历边删），且**统一走 `MainWindow.RemoveTabItem`**，
  它负责 `Items.Remove` + `Closed?.Invoke` → `Release()`；直接 `Items.Remove` 会漏释放，
  表现为"关掉再连同一服务器提示端口占用"。
- 主页 `TabItem_Home` 是普通 `TabItem`（不是 `RemoteTabItem`），按类型筛选天然不会被关；
  「关闭全部」后显式 `SelectedItem = TabItem_Home`。
### 7.6.3 主机密钥（SshHostKeys）：两个必须守住的点

- **`VerifyHostKey_Event` 返回 1（缓冲区不足）时必须把所需长度写回 `readlen`**。
  不写的话调用方不知道要多大，会用同样大小的缓冲区反复调用，最终当成"没有记录"
  → **每次连接都弹指纹确认框、而指纹每次都一样**（本 bug 已修，不要再改回去）。
- **同一条连接可能被 PuTTY 写成 `host` 或 `host:port` 两种形式**，所以：
  写入时把所有候选写法各存一份（`HostKeyCandidates`），读取时按顺序试、命中即用。
  只按"存进来那个 key"去查，一旦两次写法不同就永远查不到 → 同样表现为每次弹框。
- **PuTTY 传进来的 key 格式是 `算法@端口:主机`（端口在冒号前面）**，例如
  `ssh-ed25519@52798:127.0.0.1`。**端口是转发器的临时端口，每连一次就变**。
  因此必须用 `NormalizeHostKey()` 解析后归一成 `算法@真实端口:真实主机`，
  绝不能拿 `"127.0.0.1:端口"` 去做字符串替换（格式根本对不上），
  也不能只把主机名换掉而把临时端口留在 id 里（那样每次都是新记录）。
  回归测试：`dist\tools\HostKeyNameTest.exe <exe>`（三个不同端口必须归一成同一个 id）。
- 诊断日志：`%TEMP%\SimpleRemote\hostkey.log`，每行记录 动作/`key`/长度/SHA256 前 16 位，
  **不含任何口令**。判读：只有"已保存"没有"命中" → 写入没落库；一直"查不到"且无"已保存" → PuTTY 没触发保存回调。

### 7.6.4 转发器断开诊断（proxy.log）

- `TcpKeepAliveProxy.Pump` 在断开时记录：**方向 / 原因（FIN 还是 RST）/ 该方向断开前空闲多少秒**。
- 路径 `%TEMP%\SimpleRemote\proxy.log`，>300KB 自动重置。示例：
  ```
  2026-11-10 13:51:46.714  #1    连接建立  本机端口=14905 → 10.0.0.5:22（TCP 保活 15 秒）
  2026-11-10 13:51:47.332  #2    连接断开  方向=上行(客户端->服务器)  原因=对端正常关闭（读到 0 字节 / FIN）  断开前该方向空闲 0 秒
  2026-11-10 13:51:47.356  #3    连接断开  方向=下行(服务器->客户端)  原因=异常中断：Interrupted  断开前该方向空闲 0 秒
  ```
- 判读表（排查"过一段时间掉线"时先看这个，别再靠抓包猜）：

  | 日志表现 | 结论 |
  |---|---|
  | 空闲秒数稳定在 60/180/300/600 + FIN | 某处按**空闲时间**主动结束（服务端策略、云平台回收、shell TMOUT） |
  | RST（ConnectionReset） | 中间设备或对端**强拆**，不是正常关闭 |
  | 空闲 0~1 秒就 FIN | **与空闲无关**：会话被主动结束（shell 退出、进程被 kill、容器重启） |
  | TimedOut（重传超时） | 链路已断（网络不通/丢包） |

- 每行带**毫秒时间戳 + 全局序号 `#N`**，用来判断两条"断开"记录的**先后**；
  另有两条事件：`转发器释放（页面关闭或主动清理…）`、`PuTTY 已退出（终端会话结束）`。
  **判读顺序**：`#号小` 的那条才是**先关闭**的一侧。上行 FIN 且序号小 = 本机 PuTTY 先挂断；
  下行 FIN 且序号小 = 服务端先关。Interrupted 一般是"另一侧关闭后连带的清理"，不是故障。
- 自检工具：`dist\tools\ProxyLogTest.exe <exe>` —— 建一条连接再断开，验证日志能正常产出。
### 7.6.5 掉线排查结论：TMOUT 是客户端的死角

> 真实案例收口：Server A 每 ~30 分钟掉一次，PuTTY 报「远程主机关闭连接」，
> 直连、经跳板机、改 `ClientAliveInterval`（60 / 0）都一样。
> 最终确认：**服务器 shell 设了 `TMOUT=1800`**（30 分钟），与网络、sshd、我们的保活全部无关。

- **`TMOUT` 只统计"键盘输入"，不统计屏幕输出**。
  一边看训练日志一边不敲键 → 屏幕上很"热闹"，shell 依然判你空闲 30 分钟并 `exit`。
  这解释了"我明明在用却掉线"和"TCP 层一直有数据（日志里两个方向空闲 0 秒）"。
- **客户端无法规避**：要绕过就得定期伪造按键，属于乱注入输入（会误执行命令），明令禁止（§14 第 16 条）。
  只能在**服务端**关掉或放宽。
- 定位方法（一条命令）：会话里 `echo "TMOUT=[$TMOUT]"`，非空基本就定案；
  再 `grep -rn 'TMOUT' /etc/profile /etc/profile.d/ /etc/bash.bashrc ~/.bashrc ~/.profile` 找设置点。
- 修改：把设置它的那行删掉，或在更晚加载的 `/etc/profile.d/zz-no-timeout.sh` 里 `unset TMOUT`
  （若被 `readonly` 声明，`unset` 会失败，必须直接改源文件）。
- **区分"空闲类掉线"与"被强拆"的判据**（`proxy.log`，见 §7.6.4）：
  两个方向**空闲 0 秒 + FIN** = 会话被应用层主动结束（TMOUT、进程退出、平台回收）；
  **RST / TimedOut** = 网络或对端强拆。**空闲时长很大**才是"按空闲时间判决"。
### 7.7 文件传输页（SFTP）

- 布局：`Grid_Main` 4 行 = 双栏(*) / 分隔(6) / 下半区(180) / 状态(Auto)；
  下半区 1 行 2 列 = 队列 1.7* / 分隔 5 / 日志 1*。
- **所有 SFTP 调用必须持 `lock (_sftpLock)`**；`EnsureRemoteLocked()` 必须在该锁内调用（Monitor 可重入）。
- 传输在单个后台线程上跑（`BlockingCollection`），集合只在 UI 线程改。
- **取消排队 = 标记 + 跳过**：`BlockingCollection` 不支持移除元素，
  所以只把 `Status` 改成"已取消"，`WorkerLoop` 取到后 `if (item.Status != "等待") continue;`。
- **目录传输要"目录也入队"**：`TransferItem.IsDirectory` 是占位任务（只建目录不搬字节），
  先给父目录入队再递归子项 → 空目录也能保住结构，且父目录一定先于子项。
  路径语义：`D:\a\foo` 上传到 `/srv` → `/srv/foo/...`；远程 `/srv/bar` 下载到 `D:\b` → `D:\b\bar\...`。
- **排序：`..` → 目录 → 文件，任何列任何方向都不变**，列比较只在组内生效。
  （老代码有 `key != "Type"` 的例外，导致按"类型"升序时"文件"排到"目录"前面——那是 bug，勿回退。）
- 列头点击：`list.AddHandler(GridViewColumnHeader.ClickEvent, …)`（`GridViewColumn` 本身没有 Click）；
  标题带 ▲▼ 标记，判断列前必须 `TrimEnd` 掉标记。
- 确认框用 `MessageBox.Show(...) == MessageBoxResult.Yes`；输入用 `InputDialog`。
- 远程删目录要自己递归（`DeleteDirectory` 只能删空目录）。
- 目录下载的远程遍历必须在后台线程（`WalkRemoteDirectory`）。
- 上传目录不预先建远程目录，`Execute()` 里按文件路径懒创建。
- 自动刷新用 700ms 防抖（`DispatcherTimer`）。
- 远程"编辑"与改权限/属主**已支持多选**（见 §7.4.1）；**只有重命名仍限单选**。

### 7.8 远程文件编辑

- 下载到 `%TEMP%\SimpleRemote\edit\<host>_<port>\<远程目录哈希>\<文件名>`（哈希避免同名互相覆盖）。
- 用系统默认程序打开；**每 2 秒轮询本地文件**的 `LastWriteTimeUtc` + `Length`，
  变化后等 1.2 秒确认稳定再上传回原路径。**不要等编辑器进程退出**（VS Code 等会立刻返回）。
- **整页只有一个监控线程**（`_editWatchThread`），生命周期跟着页面；本地副本被删则 2 秒内移除该会话并写日志。
- 不做冲突检测；临时文件不自动清理。

### 7.9 关于页

- 内容全部在 `Core/AboutContent.cs`（分区 + 键值对），XAML 只有 ScrollViewer + StackPanel；
  原来的图标/作者/主页/邮箱/版本/检查更新**已全部删除**。
- `CheckUpdates()` 保留签名但**恒返回 false**（自动更新检查已停用，`UpdateServices`/`AutoUpdate` 代码仍在）。

---

## 8. 关键实测结论（别重复踩）

| 结论 | 依据 |
|---|---|
| 定制 PuTTY 的 `PingInterval` **不生效** | 注册表会话确认写入，`ss -tin` 采样 `bytes_received` 60 秒零增长 |
| `-load <会话名>` 是**被认可**的 | 造 `telnet` 会话只给 `-load`，本地监听端口收到连接 |
| Windows 默认 `KeepAliveTime` = 2 小时（= 等于没开） | 注册表未设置 |
| `SIO_KEEPALIVE_VALS` 与 `SO_KEEPALIVE` **都可用** | `KeepAliveTest.exe` 两种模式都看到探测包 |
| PuTTY 的 socket **没有** `SO_KEEPALIVE` | 同上对比实验推出 |
| **SFTP v3 协议没有 chown** | 反射确认 `SftpClient` 只有 `ChangePermissions`/`GetAttributes`/`SetAttributes`，改属主必须用 `SshClient.RunCommand("chown …")` |
| SSH.NET 2020.0.2 的方法名 | `RenameFile(old,new)`（不是 `Rename`）；`ChangePermissions(path, Int16)`；`SftpFile.UserId/GroupId` 是 **Int32 数字**，要自己读 `/etc/passwd`、`/etc/group` 映射成名字 |
| `ForwardedPortLocal` = `ssh -L`，是 direct-tcpip | 见 §7.3 保活覆盖面 |
| 独立 XAML 测试进程拿不到 App 级资源 | `StaticResource MetroFlatButton` 之类的页面放进去会报假失败，交给启动冒烟测试 |
| 项目自带的 `MessageDialog` **不能**当确认框 | 它把 `parent.Content` 换成自己且不阻塞，没有返回值 |
| **shell 的 `TMOUT=1800` 会让 SSH 每 30 分钟断一次** | 实测：`echo $TMOUT` = 1800；`proxy.log` 显示断开前两个方向空闲 0 秒 + FIN（链路从未空闲）；改 `ClientAliveInterval` 无效 |

---

## 9. 已知但未修的缺陷（避免误判为回归）

| 位置 | 问题 |
|---|---|
| `DatabaseServices.Delete()` | telnet 分支漏删 `Setting_telnet`，产生孤儿记录 |
| `DbItemSettingSsh.GetLastSetting()` | 用 `LFImpliesCR == null` 判断 `CRImpliesLF` / `CJKAmbigWide` / `CapsLockCyr` 三项（复制粘贴错误） |
| `AutoUpdate.UnZip()` | 直接拼 `entry.Name`，zip-slip 风险 |
| `RemoteControl_ssh` | 私钥明文写 `%TEMP%<Id>`，异常路径不删除 |
| `UpdateServices` | HTTP 明文源 + MD5 与包同源 |
| `DatabaseServices` | 无密码时库密钥硬编码 |
| `RemoteTabControl` vs `RemoteWinControl` | 约 200 行重复 |
| 仓库遗留 | `Home_Remote_ssh - 复制.xaml(.cs)`、`SimoleRemote_*_wpftmp.csproj` |
| telnet 页 | 未接保活转发器、未接代理 |
| RDP 页 | 未接代理 |

---

## 10. 诊断工具与验证方法（`dist\tools\`，未纳入 git）

| 工具 | 用途 | 怎么算通过 |
|---|---|---|
| `XamlTest.exe <exe>` | 在 STA 线程反射实例化自包含窗口/页面，验证 BAML | 全部 "解析 OK"、exit 0 |
| `ProxyTest.exe <exe>` | 反射加载真实产物，端到端测 `TcpKeepAliveProxy` | 4/19/4000 字节往返 OK，`KeepAliveApplied = True` |
| `MenuTest.exe <exe>` | 导出终端命令库 + 关于页内容结构 | 无空文本/换行，条数符合预期 |
| `KeepAliveTest.exe <host> <port> [reg\|ioctl]` | 直连目标测 TCP 保活是否真的发探测包 | 服务器上能看到探测 |
| `HostKeyNameTest.exe <exe>` | 验证主机密钥 id 归一化（临时端口不能进 id） | 三个不同端口归一成同一个 id、直连与非标准格式原样返回 |
| `ProxyLogTest.exe <exe>` | 验证转发器断开诊断日志能正常产出 | `proxy.log` 出现"连接建立"与"连接断开"两行 |
| `AboutTest.exe <exe>` | 验证关于页逐条复制按钮 | 行内按钮 168 个、`ToolTip` 等于该条命令 |

标准验证流程：**构建 → XamlTest → ProxyTest → MenuTest → 启动冒烟（10 秒存活 + 内存 + 无异常）→ 打包 zip**。
冒烟测试**不得清理** `C:\ProgramData\SimpleRemote\`。

---

## 11. 未覆盖 / 需真机验证

1. 所有 SFTP 端到端行为（权限/所有者显示、断线重连、目录结构、编辑自动上传）——本机无 SSH 服务器。
2. **SSH 跳板机（代理）端到端**：`ForwardedPortLocal` 握手与数据转发只能真机验。
3. ~~经 F5 的 SSH 是否还掉线~~ → **已定位**：服务器 shell 的 `TMOUT=1800`（30 分钟），与客户端保活无关（见 §7.6.5）。
   用户改完服务端后仍需实测 40 分钟以上确认。

排查手法：文件页与代理的日志都在文件页底部日志框里。

---

## 12. 技术栈与版本清单（一次性查完，别再去翻文件）

> 全部为**实际锁定版本**。改动任何一个版本号都要先确认 net40/net45 资产存在，否则编译不过。

### 12.1 运行时与构建

| 类别 | 名称 | 版本 / 值 |
|---|---|---|
| 操作系统 | Windows（本机） | x64 |
| 目标框架 | .NET Framework | **4.5**（`v4.5`，`ToolsVersion=15.0`） |
| 语言 | C# | 由 VS2019 BuildTools 内置 Roslyn 编译，**LangVersion 7.3** |
| 编译器 | csc.exe | `...\MSBuild\Current\Bin\Roslyn\csc.exe` |
| 构建器 | MSBuild | **16.11.2.50704** |
| 包管理 | NuGet | **无 nuget.exe / 无 dotnet CLI**，只能手工解压 `.nupkg` 到 `packages\` |
| 引用程序集 | Microsoft.NETFramework.ReferenceAssemblies.net45 | **1.0.3** |
| 织入 | Costura.Fody / Fody（主程序） | **3.3.3 / 4.2.1** |
| 织入 | Costura.Fody / Fody（AutoUpdate） | **3.3.2 / 4.0.2**（与主程序不同！） |
| 输出 | 单文件 exe | 当前 **3,450,368 B**（≈3.44 MB） |

### 12.2 前端 / UI

| 名称 | 版本 | 说明 |
|---|---|---|
| WPF | .NET 4.5 自带 | PresentationFramework / PresentationCore / WindowsBase |
| MahApps.Metro | **1.6.0.0** | **源码内嵌** `MahApps.Metro/`，不是 NuGet |
| Dragablz（含 Dockablz） | 源码内嵌 | `SimoleRemote\Controls\Dragablz\` |
| gong-wpf-dragdrop | 源码内嵌 | `SimoleRemote\Controls\WpfDragDrop\` |
| Hardcodet NotifyIcon.Wpf | 源码内嵌 | 托盘图标 |
| ToastNotifications | 源码内嵌 | 右下角通知 |
| WindowsFormsIntegration / System.Windows.Forms | .NET 4.5 自带 | 承载 RDP ActiveX 与 PuTTY 子窗口 |

### 12.3 后端 / 数据 / 依赖

| 名称 | 版本 | 位置 / 说明 |
|---|---|---|
| LiteDB | **4.1.4.0** | `SimoleRemote\Lib\LiteDB.dll`，加密库 `RemoteItems.db` |
| SSH.NET（Renci.SshNet） | **2020.0.2** | `packages\SSH.NET.2020.0.2\lib\net40\`，net40 零依赖，804 KB。**唯一允许的第三方依赖** |
| MemoryModule | **1.0.0.2** | `SimoleRemote\Lib\MemoryModule.dll`，内存加载 putty DLL |
| 定制 PuTTY x86 | — | `Lib\putty.dll.Compress` 494,338 B（raw deflate） |
| 定制 PuTTY x64 | — | `Lib\putty64.dll.Compress` 602,462 B；解压后 1,196,032 B；sha256 `137b222f…877e` |
| RDP ActiveX | COM GUID `{8C11EFA1-92C3-11D1-BC1E-00C04FA31489}` v1.0 | `Lib\AxInterop.MSTSCLib.dll.Compress` + `Lib\Interop.MSTSCLib.dll.Compress` |
| SharpZipLib | 随 AutoUpdate | `AutoUpdate\Lib\ICSharpCode.SharpZipLib.dll` |

### 12.4 数据库集合（LiteDB）

`Directory` / `RemoteLink` / `Setting_rdp` / `Setting_ssh` / `Setting_telnet` / `SshHostKeys` / `PuttyColor` / **`ProxyServer`**（本轮新增） / **`Setting_local`**（本轮新增）。

`Engine.UserVersion = 1`。**加可空属性 → 不用迁移；加新集合 → 不用迁移**（首次写入自动创建）。

### 12.5 自研核心组件

| 文件 | 作用 |
|---|---|
| `Core/TcpKeepAliveProxy.cs` | 本地 TCP 转发 + 逐 socket `SIO_KEEPALIVE_VALS`（15 秒） |
| `Core/SshJumpTunnel.cs` | SSH 跳板机隧道（`ForwardedPortLocal`，等价 `ssh -L`） |
| `Core/ProxyServices.cs` | 解析连接实际用哪台代理（"跟随默认"在这里） |
| `Core/TerminalCommandLibrary.cs` | 命令库（12 类 101 条），**只供关于页**使用 |
| `Core/ClipboardHelper.cs` | 剪贴板写入/读取（纯 Win32 `OpenClipboard` 系列） |
| `Core/AboutContent.cs` | 关于页全部文案（4 个区块） |
| `Container/InputDialog.xaml(.cs)` | 单/双输入框对话框（项目自带 `MessageDialog` 不能取值，必须用它） |
| `Container/ProxyDialog.xaml(.cs)` | 代理服务器编辑对话框 |

---

## 13. 命名规范（**按项目真实情况，不要套用 kebab-case / 函数 camelCase**）

> 说明：常见前端约定是"文件名 kebab-case、组件 PascalCase、函数 camelCase"。
> **本项目是 C# / .NET(WPF) 项目，上述约定一律不适用**，照抄会产生与既有代码完全不一致的风格。
> 新代码必须与下方表格一致；这也是本项目"绝对禁止"的一部分（见 §14 第 14 条）。

| 类别 | 本项目规范 | 正确例 | 禁止写法 |
|---|---|---|---|
| 文件 | **PascalCase**，与主类型同名 | `DatabaseServices.cs` | `database-services.cs` |
| XAML + 代码后置 | `类型名.xaml` + `类型名.xaml.cs` | `RemoteControl_file.xaml(.cs)` | `remote-control-file.xaml` |
| 同类型变体 | `_` 连接后缀 | `RemoteControl_ssh`、`Home_About` | `RemoteControl-Ssh` |
| 分部类分节 | 用 `.` 分节 | `HamburgerMenu.Options.cs` | — |
| 命名空间 | `SimpleRemote.<目录>` | `SimpleRemote.Core` | `simple_remote.core` |
| 类 / 结构 / 枚举 | PascalCase | `DbItemProxyServer` | `dbItemProxyServer` |
| 接口 | `I` + PascalCase | `IRemoteControl` | `remoteControlInterface` |
| **方法** | **PascalCase**（.NET 约定，**不是 camelCase**） | `GetRemoteTree()`、`BuildLoadArgument()` | `getRemoteTree()` |
| 属性 | PascalCase | `LocalPort`、`KeepAliveSeconds` | `localPort` |
| **私有字段** | `_` + camelCase | `_putty`、`_sftpLock`、`_pathComboSyncing` | `m_putty`、`_SftpLock` |
| 局部变量 / 参数 | camelCase | `linkSettings`、`targets` | `LinkSettings` |
| 常量 | UPPER_SNAKE（选项型）/ PascalCase（普通） | `OPEN_TAB`、`DESKSIZE_AUTO`、`SessionName` | `openTab` |
| 事件 / 委托字段 | `On` + PascalCase | `OnConnected`、`OnFatalError` | `onConnected` |
| 委托类型 | PascalCase，常以 `Event`/`Handler` 结尾 | `ErrorEvent`、`WindowFunc` | — |
| XAML `x:Name` | `PART_` = 模板部件；其余 `控件类型_PascalCase` | `PART_Noice`、`TextBox_Password`、`Combo_LocalPath`、`MenuItem_RemoteChmod` | `localPathBox` |
| 数据库集合 | 首字母大写，或 `Setting_<协议>` / `Setting_<域>` | `RemoteLink`、`Setting_ssh`、`Setting_local` | `remote_link` |
| 数据库 Id | `ObjectId` 字符串；默认设置固定 `"default"` | `"default"` | — |
| 缩进 / 括号 | 4 空格；**Allman**（大括号独占一行） | 全项目一致 | K&R |
| 注释 | **中文**，`///` 摘要 + 行尾 `//` | `/// <summary>切换密码</summary>` | 英文注释 |

---

## 14. 绝对禁止的操作（完整清单，编号供引用）

1. 去掉源文件 **UTF-8 BOM**；或存成 GBK/ANSI/无 BOM UTF-8（会导致中文字面量乱码）。
2. 改 `Lib\*.Compress` 的字节或文件名；破坏 `SimpleRemote.Lib.{名}.dll.Compress` 命名契约。
3. 在 `Putty.Settings`（13 字段）/ `Putty.PuttyColor` 结构体**中间**插入或重排字段（ABI 按偏移读，只能末尾追加）。
4. "修正" `SimoleRemote` 目录名与 `SimpleRemote` 命名空间的不一致。
5. 改 LiteDB 集合名/字段名而**不写迁移**；改 `Resources\RemoteItems.db` 种子库。
   （加可空属性、加新集合除外——这两种确实不需要迁移。）
6. 客户端落盘明文敏感数据；把密码/私钥写进日志/异常消息/通知文本。
7. 放宽更新校验（HTTP 明文 + XML 同源 MD5 已是弱点，不得跳过 `GetFileMd5` 比对）。
8. 在 UI 线程同步阻塞等 PuTTY 回调（`SecurityAlert_Event` 里 `Thread.Sleep(15)` 忙等 + `Invoke` 有死锁窗口，**不要复制这种写法**）。
9. **引入 SSH.NET 之外的第三方依赖**；使用 `dotnet build`。
10. 把 `bin/` `obj/` `packages/` `dist/` 提交进版本库。
11. 把 COM→文件引用的临时构建绕过留在 csproj 里；用 `git checkout --` 还原 csproj。
12. 清理 `C:\ProgramData\SimpleRemote\`（用户既有生产数据）。
13. 在注册表留实验残留（PuTTY 会话在 `HKCU\Software\SimonTatham\PuTTY\Sessions`）。
14. **把命名改成 kebab-case / 函数 camelCase**（与 .NET 项目及既有代码冲突）。
15. **使用 `AttachThreadInput`**（会焊死两条输入队列 → 剪贴板失效、终端页面消失、SHIFT 卡住，详见 lessons.md 第 26 节）。
16. 在无法确定焦点时**盲发模拟按键**（终端右键菜单已移除；此条对任何新加的功能仍然有效）。
17. 把 `gg=G`、`dd`、`p` 这类纯普通模式 vi 按键当作可一键插入的命令（一粘即执行，会改坏文件）。
18. 在延迟/异步回调里不检查 `_disposed` 与 `IsWindow(hwnd)` 就注入按键。
19. 用 `MessageDialog` 做确认/输入（它不阻塞、取不到返回值）。
20. 新增无关功能或"顺手重构"（尤其 `RemoteTabControl` vs `RemoteWinControl` 的重复，明确不在范围内）。

---

## 15. 本次未完成任务的约束规则

1. **编码规范**：全部 `.cs`/`.xaml`/`.csproj`/文档 **UTF-8 带 BOM**；改完必须回读校验 U+FFFD = 0。
2. **命名**：严格遵循 §13；新文件 PascalCase，方法 PascalCase，私有字段 `_camelCase`。
3. **接口调用格式**：
   - LiteDB 一律走 `DatabaseServices` 的封装，不要在页面里直接 `GetCollection`。
   - SFTP 一律 `lock (_sftpLock)`，且 `EnsureRemoteLocked()` 必须在锁内调用。
   - 调定制 PuTTY 只能用 `Native/Putty.cs` 里已声明的 8 个委托，**不得假设存在未导出接口**。
   - 走跳板机时"先停转发器、再断隧道"，顺序不可反。
4. **功能必须贴合需求，不加无关功能**；UI 文案用中文。
5. **失败必须降级**：增强型逻辑（保活转发、写注册表、附加窗口同步）出错要静默退回原行为，
   **不能让连接本身失败**；唯一例外是"跳板机连不上"——它必须报错（否则用户以为走了跳板实际直连）。
6. **不得声称"已验证"而实际未验证**：本机无 Linux SSH 服务器，端到端结论必须标注"待用户实测"。
7. **服务端改动只出指令不代执行**（`sshd_config`、F5 配置只给命令）。
8. **文档三件套同步更新**：`CLAUDE.md`（核心信息/约束）、`progress.txt`（进度/中断点）、`lessons.md`（坑与方案）。
9. **每次交付必须走验证流水线**：构建 → `XamlTest` → `ProxyTest` → `MenuTest` → 启动冒烟 → 打包 zip，
   并报告 exe 大小/时间、zip 大小、csproj 是否已还原（`COMReference=2`、`obj\interop=0`）。
10. **`CLAUDE.md` 不得超过 65536 B**（超了会被静默截断，末尾章节读不到）。

---

## 16. 关于页（本轮定稿结构）

顺序**按用户要求**：先快捷键，再 Linux 命令，最后新增功能。

| 顺序 | 区块标题 | 行数 | 来源 |
|---|---|---|---|
| 1 | 常用快捷键 · vi / vim | 44（6 小标题） | `AboutContent.BuildVimShortcuts()` |
| 2 | 常用快捷键 · Linux 命令行 | 36（6 小标题） | `AboutContent.BuildShellShortcuts()` |
| 3 | **Linux 常用命令** | 114（**12 小标题**） | `AboutContent.BuildLinuxCommands()` ← 复用 `TerminalCommandLibrary.Build()` |
| 4 | 本版本新增功能 | 30（5 小标题） | `AboutContent.BuildFeatures()` |

- 合计 4 区块 **224 行**（`MenuTest.exe` 实测）；功能清单 5 个小标题：连接管理 / 已打开的标签 / 终端 / 文件传输 / 其它。
- **排版回到 `ScrollViewer + StackPanel + TextBlock`**（这是定稿，不要再改成 RichTextBox/FlowDocument）。
  `TextBlock` 不可选中，所以在**每一条「快捷键 / 命令」的右边**加一个小「复制」按钮
  （`CreateCopyButton`：字号 11、透明底、无边框、`Focusable=false`、`ToolTip` = 该条命令全文），
  点一下就把**这一条命令本身**（`AboutLine.Key`）复制走。
  **注意：不是"复制全部"按钮，也不是整页选择复制**——用户明确要"每条命令右边一个复制"。
- `AboutLine.Key` 为空的行（功能说明类）**不加按钮**，只有带 Key 的 168 行才有。
- 复制走 `ClipboardHelper.SetText`，**失败不弹错误**（§7.6.1）；按钮文字临时变
  「已复制」/「再点一次」，1.2 秒后还原。**全页只用一个 `DispatcherTimer`**（`_copyTipTimer`），
  不要每行建一个计时器。
- 自检工具：`dist\tools\AboutTest.exe <exe>`
  —— 实例化关于页，数行内 `Button` 数量、抽样打印按钮 `ToolTip`。
  本轮实测：`Part_Content` 子元素 238、行内复制按钮 **168** 个、
  抽样 `ToolTip = tar -czf 压缩包名.tar.gz 目录路径`（说明携带的是命令本身）。
- **曾经的弯路（不要再走）**：
  ① 为"能选中"把整页改成只读 `RichTextBox` + `FlowDocument` → 两列布局连崩三次；
  ② 改成"右上角复制全部"按钮 → 用户要的是逐条复制。
  **结论：这类需求 = 保持原排版 + 每条一个按钮，别换承载控件。**
- 原来的图标、作者、主页、邮箱、版本号、检查更新**已全部删除**；`CheckUpdates()` 保留签名但恒返回 `false`。
- 新增内容时**只改 `AboutContent.cs`**，不要往 XAML 里塞静态文本。

---

## 17. 关于页内容与代码的同步规则（防"文档说得好听、功能已删"）

**规则：代码删了功能，关于页必须同一轮删干净；加了功能，同一轮补上。**
`MenuTest.exe` 每次都会打印区块与行数，用它核对（本轮：4 区块 / 224 行；功能清单 5 小标题 / 30 行）。

| 区块 | 行数 | 小标题 | 来源方法 |
|---|---|---|---|
| 常用快捷键 · vi / vim | 44 | 6 | `BuildVimShortcuts()` |
| 常用快捷键 · Linux 命令行 | 36 | 6 | `BuildShellShortcuts()` |
| Linux 常用命令 | 114 | 12 | `BuildLinuxCommands()`（复用 `TerminalCommandLibrary.Build()`） |
| 本版本新增功能 | 30 | **5** | `BuildFeatures()` |

`BuildFeatures()` 的 5 个小标题：**连接管理 / 已打开的标签 / 终端 / 文件传输 / 其它**。

**已从关于页删除的描述**（对应功能已被移除，不要写回去）：
- ~~终端右键菜单：复制、添加到复制列表、粘贴、从复制列表粘贴、常用命令~~
- ~~复制会同时写入 Windows 剪贴板；粘贴直接取 Windows 剪贴板内容~~
- ~~常用命令按类别分组（12 类 100 条），带中文占位符，选中即插入命令行，改完自己回车~~
- 快捷键表里的 ~~右键菜单~~ 一行

**本轮补进关于页的新内容**：
- 「已打开的标签」分组：标签右键（关闭其他 / 关闭全部 / 打开文件管理）、关闭全部后回主页且释放资源
- 终端分组：**终端内右键保持 PuTTY 原生行为**（Ctrl+Insert 复制 / Shift+Insert 粘贴 / 右键粘贴）
- 文件传输分组：F2 / Delete / F5 快捷键；Ctrl+点击、Shift+点击多选与多选后可用操作
- 连接管理分组：**「常用本地目录」是全局配置**（设置页里配），与服务器无关

---

## 18. 交付自检清单（每次改完照这个过一遍）

1. **构建**：`BUILD_EXIT=0`，并确认 csproj 已还原（`COMReference=2`、`obj\interop=0`）。
2. **XamlTest**：4 个页面全 "解析 OK"（改过 XAML 必须过）。
3. **ProxyTest**：转发器往返 + `KeepAliveApplied=True`。
4. **MenuTest**：命令库 12 类 101 条；关于页区块/行数符合 §17。
5. **启动冒烟**：进程存活 10 秒、内存正常、无异常弹窗；**不得清理** `C:\ProgramData\SimpleRemote\`。
6. **打包**：覆盖 `dist\SimpleRemote-1.2.0-fix.zip`，报告 exe 与 zip 的确切字节数与时间。
7. **文档三件套**：`CLAUDE.md` / `progress.txt` / `lessons.md` 追加本轮内容，
   并校验 **UTF-8 BOM = True、U+FFFD = 0**；`CLAUDE.md` 体积 < 65536 B。
8. **变更自检**：本轮删了哪些文件/方法、加了哪些，逐条列给用户；删除类改动要给出 grep 证据。

---

## 19. 仓库、提交与敏感信息

| 项 | 值 |
|---|---|
| 远程仓库 | `https://github.com/chengabc930919/SimpleRemote.git`（原为 `beckzhu/SimpleRemote`） |
| 分支 | `master`，已 `-u` 跟踪 `origin/master` |
| 最近提交 | `6426f1f` 新增 SFTP 文件传输页、SSH 跳板机代理与保活，标签页右键菜单 |
| 提交规模 | 已跟踪 625 个文件；该提交新增 43 个（含三件套文档） |

- `.gitignore` 在 VS 默认规则之外**本项目额外追加**：`dist/`（构建产物 + 诊断工具 + zip）、
  `CLAUDE.md.bak`（本地备份）。`bin/` `obj/` `packages/` 由原有 `[Bb]in/`、`[Oo]bj/`、`**/packages/*` 覆盖。
- **提交前必查两项，缺一不可**：
  1. `git diff --cached --name-only` 中**不得**出现 `bin/`、`obj/`、`packages/`、`dist/`，也不得有 `*.exe/*.zip`
     （`Lib/` 下的预编译依赖是**必须入库**的例外）；
  2. 全文扫一遍敏感信息：口令、私钥、真实服务器地址与端口。
     本轮已把 `progress.txt` 里的测试服务器地址脱敏为 `<用户提供的测试服务器>:<端口>`。
- **诊断日志不入库**：`%TEMP%\SimpleRemote\hostkey.log`、`proxy.log` 都在临时目录且不含口令。
- 交付物：`SimoleRemote\bin\Release\SimpleRemote.exe`（3,450,368 B）
  + `dist\SimpleRemote-1.2.0-fix.zip`（2,772,100 B）。

---

## 20. 文件浏览图标与指定程序编辑（2026-11-19）

- `RemoteControl_file` 的本地、远程列表共用 `FileNameCellTemplate`，名称左侧显示矢量图标。
  `FilePaneItem.GetItemKind()` 按目录及扩展名分成 **目录 / 文本 / 脚本 / 代码 / ZIP / JAR / 其他文件**七类；
  分类只用于显示，不读取文件内容、不改变传输与排序逻辑。
- 远程文件右键同一级相邻显示两个菜单项：
  1. 「编辑」：保持原来的 Windows 默认关联程序逻辑；
  2. 「自定义编辑」：通过 `OpenFileDialog` 选择本机 `.exe`，本次选中的全部文件都用该程序打开。
- 两个入口都复用原有的“下载到临时目录 → 单监控线程检测保存 → 自动上传回原路径”流程。
  指定程序只决定如何启动本地副本，不建立或修改 Windows 文件关联，也不持久化 exe 路径。
- 当前仓库基线是 `5239eef`；§19 中 `6426f1f` 与“待提交 5 项”属于上一轮历史记录，不是当前 Git 状态。
- 本轮产物：`SimpleRemote.exe` 3,456,512 B；`SimpleRemote-1.2.0-fix.zip` 2,774,350 B。
- 真机边界：XAML、分类与启动参数已做本地验证；远程文件保存后自动回传仍需连接真实 SSH/SFTP 服务器实测。

---

## 21. 主窗口退出与 PuTTY 线程清理（2026-11-19）

- 保留原托盘语义：启用托盘时点主窗口叉号仍隐藏到托盘；未启用托盘时才真正退出。
- 真正退出统一经过 `ExitApplication()` / `MetroWindow_Closing`，先关闭全部远程标签，触发各连接控件的 `Release()`，再释放托盘资源。
- SSH / Telnet 的 `Putty_Create` 工作线程设为后台线程，避免清理异常时前台线程继续阻止进程结束。
- 托盘菜单「退出」和启动错误对话框的退出动作也走同一清理路径，不再直接跳过标签释放。
- 本机已在 `TrayIcon=False` 下用 `CloseMainWindow()` 验证进程自行退出；真实 SSH / Telnet 连接中的退出仍需真机复验。

---

## 22. SimpleRemote 的 JDK 8 移植与主页调整（2026-12-18）

**当前目标**　在 Windows 上开发能覆盖原版所有功能的 Java 8 客户端。Java 源码、资源、测试和构建都放在 `java8/`。原版继续作为行为参照，保留工作区已有修改。当前还有显著差异，不能宣称完全等价。功能验收表是 [java8/PORTING.md](java8/PORTING.md)，使用说明见 [java8/README.md](java8/README.md)。本节补充 §12–§21，原版的 .NET 命名、编译、BOM 和依赖约束不直接套到 Java 工程。

### 22.1 技术栈与版本依据

| 范围 | 核实的版本与用途 |
|---|---|
| 本机系统 | Windows x64 10.0.19045，Windows PowerShell 5.1.19041.6456，curl.exe 8.13.0。以上为本次环境，不是最低系统版本声明 |
| 原版方案 | `MetroApp.sln`，C#、.NET Framework 4.5、WPF、WinForms 互操作，ToolsVersion 15.0，VS2019 Build Tools，MSBuild 16.11.2.50704，net45 引用程序集 1.0.3。原记录列 C# 7.3，三个 .csproj 未单独锁 LangVersion |
| 原版程序及界面 | SimpleRemote 1.2.0.0、MahApps.Metro 1.6.0.0、AutoUpdate 1.0.0.0。Dragablz/Dockablz、WpfDragDrop、托盘与通知控件为仓库源码，未确认独立发布号 |
| 原版本地服务、存储和原生组件 | LiteDB 程序集 4.1.4.0，SSH.NET 2020.0.2（net40），MemoryModule 1.0.0.2，定制 PuTTY x86/x64 压缩资源没有已核实的上游版本。MSTSCLib、AxMSTSCLib COM 类型库 1.0，原版分别使用客户端 7 与 9。此机 mstsc.exe、mstscax.dll 文件版本均为 10.0.19041.4522 |
| 原版打包 | 主程序 Costura.Fody 3.3.3、Fody 4.2.1，更新程序 Costura.Fody 3.3.2、Fody 4.0.2、SharpZipLib 文件版本 1.1.0.145。各组件版本以程序集、packages.config、csproj 和二进制文件属性为准 |
| Java 运行与构建 | Oracle JDK 与 javac 1.8.0_321，JRE 1.8.0_321-b07，HotSpot 64 位 25.321-b07，class 主版本 52。JavaFX 8.0.321-b07 带 WebView/WebKit，AWT 托盘、字体与 Swing 文件系统接口来自同一 JDK。构建使用 PowerShell、javac、jar，无 Maven、Gradle 或 npm 构建步骤 |
| Java 前端 | JavaFX Controls、CSS、WebView、HTML 与 JavaScript。xterm.js 4.19.0 由 `org.webjars.npm:xterm` 本地加载，不使用在线页面或 Node 服务 |
| Java 协议层 | `com.github.mwiede:jsch:2.28.9` 提供 SSH、端口转发、SFTP，`org.bouncycastle:bcprov-jdk18on:1.87` 提供密码算法，`commons-net:commons-net:3.12.0` 提供 Telnet，运行时需要 `commons-io:commons-io:2.20.0`。RDP 目前使用系统 mstsc，未嵌入 |
| Java 存储与 Windows 互操作 | JDK 8 Properties、NIO、JCE 与 Windows 当前用户 DPAPI，`net.java.dev.jna:jna:5.17.0` 和 `net.java.dev.jna:jna-platform:5.17.0`。这是本地桌面应用，没有独立 HTTP 后端、数据库服务器或 REST 接口 |
| 测试工具 | Python 3.13.8、AsyncSSH 2.24.2。本机隔离目录还有 cryptography 51.0.1、cffi 2.1.1、pycparser 3.12、typing_extensions 4.16.0。仅用于测试，不随运行包发布。Java 测试用 `-ea` 和 JavaFX 图形桌面 |

### 22.2 文件职责和命名

| 文件或符号 | 现行约定与职责 |
|---|---|
| 原版 | 继续按 §13。目录保留 `SimoleRemote`，命名空间 `SimpleRemote.*`。类、方法和属性 PascalCase，私有字段 `_camelCase`，参数和局部变量 camelCase，接口前缀 I。XAML 与后置成对，保留 `RemoteControl_file.xaml.cs`、`PART_` 及原始集合名 |
| Java 目录和文件 | `java8/src/remote/`，包名 `remote` 小写。源文件与主类型同名，类型及内部类 PascalCase，现有缩写 `UI`、`Rdp` 保留。4 空格，左花括号同一行。方法、参数、成员及局部变量 lowerCamelCase，如 `showWorkspace`、`initialDirectory`、`keyInfo`。常量 UPPER_SNAKE_CASE，如 `CRYPTPROTECT_UI_FORBIDDEN`、`OPTIONS` |
| 应用与控件 | `Main.java` 管生命周期、主页树、标签、设置和托盘。`Editor.java` 复用主机表单与协议默认设置。`UI.java` 放弹窗、线程调度及通用表单。控件 ID 用 lowerCamelCase，如 `terminalFont`、`localDir`、`remoteDir`，界面文案用中文 |
| 模型与存储 | `Profile.java` 管校验、UUID、设置继承与跳板机解析。`Vault.java` 独占锁、加解密、保存、指纹。键名如 `item.<id>.<field>`、`defaults.<协议>.<field>`、`key.[主机]:端口`、`defaultJump`、`local`。协议值 `SSH`、`Telnet`、`RDP`、`目录`、`跳板机` 与现有比较逻辑一致 |
| 会话与文件 | `Connection.java` 管网络、认证、保活及隧道，`Terminal.java` 管输入输出、重连与释放，`Screen.java` 接 WebView，`Rdp.java` 启动系统客户端。`Browser.java` 管双栏、队列、编辑监视，`Transfers.java` 管递归、路径和覆盖保护 |
| 资源、脚本与测试 | `resources/terminal.html`、`style.css`、`commands.txt` 用小写文件名，CSS 类如 `profile-form`，JS 函数如 `init`、`display`。`build.ps1`、`run.cmd`、`dependencies.txt` 保持固定入口。PowerShell 参数如 `-Package`，环境变量如 `JDK8_HOME`。`test/Checks.java`、`ProtocolChecks.java` 沿用 Java 风格，`test/loopback.py` 用 snake_case 函数与 PascalCase 类 |
| 交付和记录 | 新版 `build/SimpleRemote-JDK8.jar`、`build/SimpleRemote-JDK8.zip`，保留相对位置 `../lib/`。根目录 `CLAUDE.md`、`progress.txt`、`lessons.md` 只追加，保留首个 BOM 和旧字节。`java8/README.md`、`java8/PORTING.md` 更新当前说明，UTF-8 无 BOM、LF |

### 22.3 用户指定的交互及兼容边界

1. 主机树与配置都在固定“主页”内。切到 SSH、Telnet、SFTP 后，工作区占满标签下方，不能在左边永久保留主机栏。编辑和删除走右键，保留 F2、Delete 和多选。选中目标、确认子项范围后才允许删除。
2. SSH 与 Telnet 字体使用系统等宽字体下拉，未指定时优先新宋体。旧库已有明确字体要保留。Windows 可能显示 `NSimSun`，表单、全局默认、实际渲染三处要一致。
3. 每个 SSH 连接独立保存默认本地目录 `localDir`、默认远程目录 `remoteDir`，可浏览本地路径。新建留空时本地回桌面，远程回家目录。全局 `local` 存常用本地目录，每台主机 `remote` 存常用远程目录。旧版缺少新字段时兼容原先的首个常用项，空值与缺字段不同。
4. 仅在“主页 → 设置 → SSH 跳板机”维护跳板机。未配置时下拉只显示直连、跟随全局默认。设置中的增删改和设默认立即保存。指定项缺失或默认未配置时明确报错。跳板机全局独立，不能随目录删除。
5. 新装默认免输主密码，主密码可在“设置 → 常规 → 启动保护”设置、更改、取消。旧 Java 密码库保持密码保护，不能未解锁就自动降级。设置页显示连接库实际路径。原 WPF LiteDB 尚未导入。
6. 终端右键保持粘贴。文件页“编辑”和“自定义编辑”并列，后者只选本次程序，保存回传共用一套监视。文件页和终端都应在真正退出时释放资源。点叉隐藏到托盘和真正退出要分开处理。

### 22.4 未完成任务必须遵循的接口与安全约束

- 入口 `Main.start` 按 `-Dremote.home` 或 `user.home/.simpleremote8` 查找 `connections.vault`。同名 `.lock` 是并发保护。配置变更经 `Vault.update`，先写快照、同步文件、原子替换，再刷新内存。禁止把读失败、密码错误或账户不符当作空库重建。
- 密码格式 `0x53524a01` 保持 16 字节随机盐、PBKDF2WithHmacSHA256 600000 轮、256 位密钥。账户格式 `0x53524a02` 用当前 Windows 用户 DPAPI 包装随机 32 字节密钥，先写封装长度再写封装数据。两种格式随后均为 12 字节随机 IV 与 AES-GCM 密文，认证标签 128 位。禁止将免密改成固定密码、明文文件、所有用户可解锁的机器级保护。迁移电脑或账户前先在原机设置主密码再导出副本。
- 不在代码、日志、记录、命令行、RDP 文件、截图或提交中放真实凭据、私钥和解密后的库内容。客户端认证必须在本地处理必要数据，缩小驻留范围。远程编辑临时文件可能含明文业务内容，须提示保留位置与风险。不得为便于编辑而自动执行下载文件。
- LiteDB 导入只处理经授权的副本。按 §12.4 的九个集合建立映射，校验旧标识、父子引用、默认项、凭据、代理和主机密钥格式。破坏性字段改名、格式升级必须有迁移和回滚验证。禁止修改原库、种子库、PuTTY 注册表或覆盖已有 Java 库。
- 连接先做 `Profile.validate`，再解析 `effective` 与 `jump`。SSH 指纹基于真实主机和端口，跳板机另验。首次需用户核对，变化时拒绝。禁止关闭严格校验、以随机转发端口代替目标标识、跳板失败自动直连或把重连当成断点续传。
- WebView 只加载本地资源。传入终端内容经 UTF-8 和 Base64 编码，不拼接原始服务器文本为脚本。界面更新走 JavaFX 应用线程，网络、传输、监视放后台。SFTP 单通道操作串行化，不在界面线程等待需要界面响应的任务。
- 禁止跟随未经核验的链接递归删除或覆盖，禁止把服务端返回名称直接拼成本地路径。覆盖前确认，写失败不可先删目标。编辑竞争、部分成功、队列取消、关闭期间未完成回传必须有可见反馈。未验证 ACL 和属主保留前不得承诺无损覆盖。
- 保持 JDK 8、UTF-8 和项目现有命名。禁止引入要求更高 Java 版本的字节码、未经核对的第三方二进制或跳过 SHA-256 校验。不要修改原版原生 ABI、临时去掉 COM 引用、恢复已移除菜单或擅加联网更新。只处理用户指定范围，未经指示不清库、不覆盖他人改动、不提交、不推送。
- 复验从 `java8/` 执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test` 和 `python -B -X utf8 test\loopback.py --package`。锁定七个运行依赖，使用带 JavaFX/WebKit 的真正 JDK 8。Java 端源码与测试都显式 `-encoding UTF-8`。本地回环、静态检查、真机验收分别记录，不得混报。

---

## 23. JDK 8 交接基线与新建 SSH 表单（2026-12-18）

本节与 §22 一起使用。§22.1–22.4 保留全项目技术表、文件职责、数据格式与安全规则。本次变更只精简**全新 SSH 连接**的表单。主机编辑、复制、协议模板、Telnet、RDP、跳板机仍各走原有路径。完整版功能对照见 [java8/PORTING.md](java8/PORTING.md)，运行与构建见 [java8/README.md](java8/README.md)。

### 23.1 技术边界和版本

| 层次 | 当前基线 | 核对位置 |
|---|---|---|
| 原版对照 | SimpleRemote 1.2.0.0，C#、.NET Framework 4.5、WPF、MahApps.Metro 1.6.0.0、LiteDB 4.1.4.0、SSH.NET 2020.0.2、MSTSCLib 类型库 1.0、定制 PuTTY。原生资源与内嵌控件未标出的版本不推定 | `MetroApp.sln`、`SimoleRemote/`、`MahApps.Metro/`、`AutoUpdate/`，构建与织入版本沿用 §22.1 |
| Java 客户端 | Windows x64，Oracle JDK、javac 1.8.0_321，JavaFX 8.0.321-b07，字节码 52。界面用 JavaFX Controls、CSS、WebView、本地 HTML 与 JavaScript，字体枚举用 AWT | `src/remote/Main.java`、`Editor.java`、`Screen.java` 以及 `resources/`。下文工程内路径相对 `java8/` |
| 协议和终端 | JSch 2.28.9、Bouncy Castle 1.87、Commons Net 3.12.0、Commons IO 2.20.0、xterm.js 4.19.0。RDP 当前交给系统 mstsc.exe | `Connection.java`、`Terminal.java`、`Rdp.java`、`Browser.java`、`Transfers.java`。客户端直接连接服务器，无自建 HTTP 后端或 JSON 请求契约 |
| 存储 | JDK 8 Properties、NIO、JCE、AES-256-GCM、Windows 当前用户 DPAPI，JNA 与 JNA Platform 均为 5.17.0 | `Profile.java` 和 `Vault.java`。Java 不使用 LiteDB 或 SQL。启动参数 `-Dremote.home` 指向目录，默认文件为 `%USERPROFILE%\.simpleremote8\connections.vault` |
| 工具和测试 | Windows PowerShell 5.1.19041.6456、curl 8.13.0、Python 3.13.8、AsyncSSH 2.24.2。七个运行依赖的版本、路径与 SHA-256 以 `dependencies.txt` 为准 | `build.ps1`、`run.cmd`、`test/Checks.java`、`test/ProtocolChecks.java`、`test/loopback.py`。Python 依赖不随软件分发 |

### 23.2 命名、控件与保存约定

- Java 包 `remote` 小写，文件与主类型同名，类、界面组件及内部类型用 PascalCase，如 `Editor`、`Browser.Pane`。方法、参数、局部变量和实例字段用 lowerCamelCase，如 `displayEditor`、`fresh`、`newSsh`、`heading`。常量如 `OPTIONS`、`PASSWORD`、`WINDOWS` 用 UPPER_SNAKE_CASE。Java 四空格缩进，左括号同行。WPF 沿用 §13 的 PascalCase 方法、`_camelCase` 私有字段和 XAML 后置配对。
- JavaFX 控件 ID 与数据字段分开。`#terminalFont` 对应 `font`，`#localDir` 和 `#remoteDir` 分别对应两项主机默认目录。CSS 类如 `profile-form`，JS 函数如 `display`。PowerShell 入口与参数保留 `build.ps1 -Test -Package`，环境变量用 `JDK8_HOME` 等大写形式。Python 函数用 snake_case。固定资源名、入口名、包名和库键不能为追求同一风格而改名。
- 普通新建经 `Main.create → Profile.defaults → Main.displayEditor → Editor`。`newSsh` 同时要求非模板、类型 SSH、名称为空且库中无该 ID 的类型记录。仅此分支移除顶部“新建 SSH”、下方提示、分隔线、“备注”和“会话选项／跟随协议默认设置”。首行是名称。仍需提供主机、端口、用户、密码、私钥、跳板机、本地和远程默认目录、常用远程目录、打开方式、字符集、配色、字体和字号。
- 新建沿用协议模板提供的初值。新建时没有继承勾选框，缺失 `inherit` 按未跟随处理。已有主机的 `description` 和 `inherit` 不删除。选中旧项或取消新建调用 `details()` 恢复页头。`Editor.apply()` 校验通过后由 `Vault.update(p::save)` 提交，成功再刷新和重选。只改变表单，不升级库头或集合结构。
- 保留用户前序要求。主机树与配置仅在主页，编辑、删除在右键菜单，切到内置会话使用全宽。跳板机仅在设置维护，未配置时只有直连和跟随全局默认。字体为下拉，未明确配置时用新宋体。主密码可选，设置可查实际库位置。SFTP 仍区分每机默认路径、全局本地收藏和各机远程收藏，编辑和自定义编辑并列。

### 23.3 禁止操作及继续开发的约束

1. 禁止因删除一行会话选项而移除具体终端参数，禁止全局删除共享字段或把编辑、复制、模板误判为新建。不能清空旧记录来模拟新页面。
2. 禁止将密码、私钥、解密后的连接库、认证值写入代码、日志、脚本参数或提交。旧库密码错误、损坏、跨账户解锁失败或锁冲突时不重建库。迁移只读原库副本，破坏性字段变化须有映射、备份及可验证的回滚办法。
3. 禁止跳过主机密钥验证、跳板机不可用时暗中直连、写操作断线后盲目重放、上传失败前先删原件。SFTP 单通道串行，界面更新回到 JavaFX 线程。终端使用本地资源和既有编码桥接。RDP 仍须区分启动外部进程与真正内嵌。
4. 保持 JDK 8 与 JavaFX 8 兼容，禁止无依据新增依赖、绕过哈希校验、提交本地连接库、私钥、锁、构建产物、依赖缓存或临时测试数据。不能顺手改无关原版代码，不能以强制推送处理远端分叉。
5. 修改前先查编码和换行。Java 文本严格 UTF-8 无 BOM、LF，编译显式 `-encoding UTF-8`。三份根记录只追加，保留原 BOM 和旧字节。Git 的换行规范化与工作区字节完整性分别验证。每次表单调整要同时测新建、取消、旧连接回显，跨会话改动再做回环测试。

## 24. Java 8 单文件版、F5 会话与原版图标（2026-12-21）

本节更新 §22、§23 涉及的 Java 运行包、连接库、终端和保活约定。旧文中的七个依赖、AES-256 新库、运行时 Base64 终端桥接和仅分发 ZIP 已过时。原版 WPF 及已有主页、文件管理等要求继续按 §13、§22、§23 执行。用户以同机、同配置的原版 EXE 为参照，要求直连 F5 及经其跳转的交互都流畅，打开 JAR 后窗口和任务栏显示原版图标，交付一个可直接运行的 JAR。

### 24.1 组件、版本和职责

| 范围 | 本轮依据 |
|---|---|
| 原版对照 | SimpleRemote 1.2.0.0，C#、.NET Framework 4.5、WPF、MahApps.Metro 1.6.0.0、LiteDB 4.1.4.0、SSH.NET 2020.0.2、定制 PuTTY DLL（上游版本未确认）。其余原版构建、COM 和打包版本见 §22.1。本次只读取原版代码、历史记录及 ICO |
| Windows 构建 | Windows 10 x64 19045，Windows PowerShell 5.1、PresentationCore、Oracle JDK 1.8.0_321，javac 显式 UTF-8、source/target 8，class 52。用 jar 打包，curl.exe 按 dependencies.txt 下载并核对 SHA-256。无需在目标机安装构建工具 |
| 桌面前端 | JavaFX 8.0.321-b07 Controls、CSS、WebView/WebKit、SwingFXUtils、AWT SystemTray。另测 Oracle JRE 1.8.0_202-b08。目标机 1.8.0_101 需自带 JavaFX/WebKit，精确内核版本随 JRE。终端使用本地 HTML、ES5、xterm.js 4.19.0、core-js-bundle 3.49.0 |
| 协议和加密 | mwiede JSch 2.28.9（SSH、direct-tcpip、SFTP），Commons Net 3.12.0 与 Commons IO 2.20.0（Telnet），Bouncy Castle bcprov-jdk18on 1.87。RDP 仍调用系统 mstsc.exe，见 §22.1 |
| 本地存储和互操作 | JDK 8 Properties、NIO、JCE，Windows DPAPI、Shell32、Ws2_32 经 JNA 5.17.0、JNA Platform 5.17.0 访问。协议层与 UI 同进程，无独立 HTTP 后端、REST 接口或数据库服务。Java 连接库与原版 LiteDB 分开 |
| 验证工具 | Python 3.13.8、AsyncSSH 2.24.2 临时回环服务，Java -ea、JavaFX 图形桌面。Node.js 24.13.1 自带 Acorn 仅验 ES5 语法，Pillow 12.0.0 仅核对图像像素。测试组件不加入八个运行依赖 |

### 24.2 文件、组件、变量和接口命名

- 原版保留 SimoleRemote 目录和 SimpleRemote.* 命名空间，XAML 与 .xaml.cs 同名配对，类、方法、属性 PascalCase，接口前缀 I，字段 _camelCase，局部变量 camelCase，保留 PART_ 和 RemoteControl_ssh 等现有名字。
- Java 用 4 空格，包 remote 小写，java8/src/remote 和 test 下源文件名与 PascalCase 类型同名，保留 UI、Rdp 等写法。方法、实例字段、参数和局部变量 lowerCamelCase（showWorkspace、lastRead），常量 UPPER_SNAKE_CASE（MAX_PENDING、IDLE_MS）。standalone/Launcher.java 单独用默认包，入口 Launcher，应用入口 remote.Main。
- Main 管窗口、标签和托盘，UI.Icons 共享图像，Editor 管表单，Profile 管配置和跳板选择，Vault 管加密快照，Connection 管协议与隧道，KeepAliveSocket.Factory 管本机出站套接字，Terminal 管输入与会话生命周期，Screen 管页面和输出流控。Browser、Transfers 和 Rdp 职责见 §22.2。
- 资源 terminal.html、style.css、commands.txt 用小写，CSS 类和生成资源用短横线（profile-form、xterm-es5.js、logo-32.png），DOM/JavaFX 控件 ID 和 JS 函数变量用 lowerCamelCase（screen、terminalFont、batchText、lastFrame）。保留 xterm 内部符号原名。PowerShell 入口 build.ps1、开关 -Standalone、变量 $startWrite，环境变量 JDK8_HOME、SR_TEST_PORT。Python 文件和函数 snake_case、类 PascalCase、模块常量大写。Java 测试 Checks、ProtocolChecks、LatencyChecks 采用 Java 命名。
- 数据键沿用 item.<id>.<field>、defaults.<协议>.<field>、key.[主机]:端口、defaultJump 等，字段 lowerCamelCase，协议值与 §22.2 一致。保留旧字段和 UUID 引用。先校验，再 Vault.update 写整份快照，成功后刷新界面。
- 页面只加载包内资源。Java 调用 init(size,light,font)、display(text)，JavaScript 通过 alert 传 D 加输入原文、R 加十进制列数和行数（逗号分隔）、E 加错误说明、单独 W 表示本批解析完成。按连接字符集转换网络数据。JavaFX 线程只处理 UI，后台读线程等待缓冲，输入和 resize 单线程保序。禁止把远端输出拼进可执行脚本。

### 24.3 运行和维护约定

1. 在 java8 目录执行 powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Standalone。交付 build\SimpleRemote-Standalone.jar，使用 java -jar .\SimpleRemote-Standalone.jar。普通 -Test 不会更新单文件包。Launcher 保留 lib/ 下原始签名 JAR，启动解压至独立临时目录，关闭类加载器，正常退出清理依赖。不要把本机库、凭据和测试资源打入包。
2. 原图为 SimoleRemote/Icon/Logo.ico。构建读取 16、24、32、48、64、128 像素帧并保留透明度。启动对话框、主窗口和独立窗口使用 Stage 图标，托盘用 32 像素帧。进程显式 AppUserModelID 为 SimpleRemote.Java8，设置失败保留窗口图标。系统资源管理器中的 .jar 文件图标由系统关联管理。
3. 库默认在 %USERPROFILE%\.simpleremote8\connections.vault，可在 -jar 前用 -Dremote.home 指定数据目录。头 0x53524a03 为主密码、04 为 DPAPI 自动解锁，AES-128-GCM，随机 12 字节 IV、128 位认证标签。主密码使用 16 字节随机盐和 PBKDF2WithHmacSHA256 600000 次，自动模式用 DPAPI 保护随机 16 字节密钥。旧头 01、02 仍需支持 AES-256 的运行时，认证、解析并关闭旧输入流后再原子替换。迁移前备份。跨机先在原机设主密码并正常退出，另行复制库，运行包不含用户数据。
4. SSH 终端以 xterm-256color 和实际行列申请 PTY，握手期间尺寸变化在连接后补发。Ctrl+L 发送 U+000C，保留 Ctrl+Insert、Shift+Insert、右键及多行粘贴确认。Screen 缓冲上限 32768 个 UTF-16 代码单元，一次仅提交一批待确认数据。xterm 初次调度使用微任务，解析完成后距上次主动刷新至少 16 ms 时提前处理待绘行。等宽 ASCII 分段绘制，宽字符、复杂属性和异常保留原生绘制及 DOM 回退。
5. 原版证据见 §7.5、§7.6.4、§7.6.5、§8 与 TcpKeepAliveProxy.cs。Java 能直接控制出站 Socket，SO_KEEPALIVE 加 SIO_KEEPALIVE_VALS 空闲 15 秒、未响应每 3 秒探测。SSH、SFTP 另有 JSch 15 秒心跳、连续无响应上限 3 次。跳板会话和隧道内目标分别认证和保活。跳板机到目标的底层 TCP 由跳板机控制。Telnet 只加 TCP 保活。默认诊断 %TEMP%\SimpleRemote8\proxy.log，达到 300 KiB 后下次写入重置。

### 24.4 禁止操作及验收约束

- 不得跳过指纹校验、在跳板不可用时静默直连、用自动键入干预远端 Shell、重放未知结果的命令或上传、在新文件成功落地前删除原件。保活不能保证服务器永不主动退出。日志不得包含密码、私钥、会话正文、认证材料或解密快照。
- 禁止删除、重建、截断或覆盖无法解锁的用户库。禁止无版本、无迁移、无备份与回退方案变更存储格式或原版集合。禁止修改全局 JCE 策略、TCP 注册表、系统 JAR 文件关联或服务器超时策略来掩盖客户端问题。
- 不得引入不兼容 Java 8 的语法或依赖、绕过八个依赖哈希、拆散签名包、在 JavaFX 线程阻塞网络或等待输出队列。xterm 改版先审查 49 个包装函数、写入调度及私有渲染接口，再验 ES5、普通与复杂样式、Canvas 失效回退、输出顺序、关闭唤醒和交互耗时。
- 保持中文界面和文档。Java 工程文本用 UTF-8 无 BOM、LF。三份根记录只追加，保留既有 BOM 和换行，校验原前缀哈希、严格 UTF-8 和替换字符。禁止顺带修改原版、用户未提交内容或无关功能，未经本次授权不提交、不推送。
- 回归入口见 java8/README.md。--keepalive 与 --latency 分开运行，分别检查心跳和显示耗时。最终验收要在目标 8u101 对照同机 EXE，分别核对 F5 直连、经 F5 跳转、实际 vi、选区、长时间空闲及任务栏。回环和静态语法检查不能代替真机。

## 25. Java 终端默认外观与用户反馈（2026-12-21）

SSH 和 Telnet 默认字号为 18，深色背景为纯黑（`#000000`）。已有连接及协议模板中保存的字号和浅色选项继续生效。

用户反馈 Java 版终端仍有轻微卡顿，且在 vi 搜索时输入 `/测试` 总是显示 `/c测试`，原版 EXE 没有多出首字母的现象。两项均保持未解决状态。按用户本次要求仅记录，不分析、不修复。

---

## 26. Windows 客户端交接与常用字体定稿（2026-12-20）

本节补录 12 月 20 日的本机状态。12 月 21 日合并后的运行包、加密和终端协议见第 24、25、27 节。当前仓库位于 `E:\Git\SimpleRemote`，分支 `master`，本轮开始时提交为 `2fddacb`。本机路径和固定字体策略见本节。历史机器的安装路径和版本不能直接套用。功能差异与验收清单见 [java8/PORTING.md](java8/PORTING.md)，操作步骤见 [java8/README.md](java8/README.md)。进展见 [progress.txt](progress.txt) 第四十九节，排障见 [lessons.md](lessons.md) 第 55 节。

### 26.1 两套工程与版本依据

| 范围 | 核对结果 |
|---|---|
| 本机环境 | Windows 10 Pro 10.0.19041.1052、Windows PowerShell 5.1.19041.1023、Git 2.52.0.windows.1、curl 7.55.1（WinSSL）、mstsc.exe 10.0.19041.1。仅为本次环境记录 |
| Java 客户端 | Oracle JDK、javac 1.8.0_181，JRE 1.8.0_181-b13，64 位 HotSpot 25.181-b13，JavaFX 8.0.181-b12，class 主版本 52。当前 JDK 在 `D:\jdk1.8`。旧记录另有 8u321 的验证结果。两者不应混作同一轮测试 |
| 桌面界面 | JavaFX Controls、CSS、WebView 和随 JDK 提供的 WebKit，HTML、JavaScript、本地 xterm.js 4.19.0。AWT 用于托盘和桌面编辑，Swing FileSystemView 用于桌面路径。SSH 表单已取消 AWT 字体扫描 |
| 网络与原生接口 | mwiede JSch 2.28.9 处理 SSH、端口转发和 SFTP，Bouncy Castle bcprov-jdk18on 1.87，Apache Commons Net 3.12.0 处理 Telnet，Commons IO 2.20.0，JNA 和 JNA Platform 5.17.0。连同 xterm 共七个 JAR，坐标、版本和 SHA-256 以 [dependencies.txt](java8/dependencies.txt) 为准 |
| 数据与服务 | 应用直接访问 SSH、Telnet、SFTP 和系统 RDP 客户端，无自建 HTTP 后端、REST 接口、JSON 请求体或独立 SQL 服务。Java 使用 JDK 8 Properties、NIO 文件锁、JCE AES-256-GCM 与原子替换。主密码模式用 PBKDF2-HMAC-SHA256、16 字节随机盐、600000 次迭代，免主密码模式由 Windows 当前用户 DPAPI 保护随机密钥 |
| 构建和测试 | `build.ps1` 调用 curl.exe、javac、jar、java，启动脚本为 `run.cmd`。本机 Python 3.13.3，SSH 回环工具按项目要求使用 AsyncSSH 2.24.2。该依赖只用于隔离测试，本机本轮未安装。上次 Python 3.13.8 的结果单列在第四十六节 |
| WPF 对照 | `MetroApp.sln` 中有 SimoleRemote、MahApps.Metro、AutoUpdate。SimpleRemote 1.2.0.0，.NET Framework 4.5、WPF、WinForms 互操作、MahApps.Metro 1.6.0.0。项目 ToolsVersion 15.0，历史工具链为 VS2019 Build Tools、MSBuild 16.11.2.50704、C# 7.3，未在 csproj 单独锁定语言版本 |
| WPF 存储与控件 | LiteDB 4.1.4.0、SSH.NET 2020.0.2、MemoryModule 1.0.0.2、MSTSCLib / AxMSTSCLib 类型库 1.0，使用客户端 7 和 9。定制 PuTTY x86/x64、源码内嵌 Dragablz、Dockablz、拖放、托盘、通知控件无可核实的独立上游版本，勿猜测 |
| WPF 打包 | 主程序 Costura.Fody 3.3.3、Fody 4.2.1。AutoUpdate 1.0.0.0 使用 Costura.Fody 3.3.2、Fody 4.0.2、SharpZipLib 1.1.0.145。主程序的在线检查入口已移除。原版版本依据见第 22.1 节及各项目 packages.config，本轮未重编 WPF |

### 26.2 文件、组件、变量和协议约定

| 对象 | 约定和现有示例 |
|---|---|
| 目录与工程 | 保留磁盘目录 `SimoleRemote/` 与命名空间 `SimpleRemote` 的拼写区别。Java 工程位于 `java8/`，包为全小写 `remote`。保留 `CLAUDE.md`、`lessons.md`、`progress.txt`、`README.md`、`PORTING.md` 等固定名称 |
| Java 源码 | 文件名与主类型同名。类、组件、接口、内部类型用 PascalCase，如 `Main.java`、`Editor`、`Browser.Pane`、`Connection.Questions`。方法、参数、实例字段及局部变量用 lowerCamelCase，如 `optionsForType`、`checkFonts`、`newSsh`、`remoteSize`。常量用 UPPER_SNAKE_CASE，如 `OPTIONS`、`XTERM`。四空格缩进，左括号同行 |
| JavaFX 与资源 | 控件 ID 用 lowerCamelCase，如 `terminalFont`、`localDir`、`remoteDir`，查找时加 `#`。CSS 类如 `profile-form`，资源名 `style.css`、`terminal.html`、`commands.txt`，JS 函数如 `init`、`display`、`paste`。不要把文件名、控件 ID 和连接库键统一改成连字符格式 |
| 存储与接口 | `item.<id>.<字段>`、`defaults.<协议>.<字段>`、`key.<端点>`、`defaultJump` 为现有键。`terminalFont` 对应 `font`。`Profile.endpoint()` 用真实主机和端口标识信任对象。终端桥接中输入消息以 `D` 开头，尺寸为 `R列数,行数`，错误以 `E` 开头。Java 向网页传递的文本经 UTF-8 和 Base64 编码，远端读写按会话字符集转换 |
| 原版与工具 | C# 类型、方法和属性用 PascalCase，私有字段沿用 `_camelCase`，事件如 `TreeView_KeyDown`，控件保留 `PART_` 前缀及既有例外。XAML 与同名 `.xaml.cs` 配对。PowerShell 参数 `-Jdk/-Run/-Test/-Package`，变量如 `$classes`。Python 模块小写，函数用 snake_case，类用 PascalCase，环境变量如 `JDK8_HOME`、`SR_TEST_PORT`。产物名保持 `SimpleRemote-JDK8.jar` 和 `SimpleRemote-JDK8.zip` |

### 26.3 用户已确定的功能要求

1. **中文与范围。** 使用中文界面、说明、进度及交付回复。功能对照优先查两个工程当前可达的代码路径。用户要求“先不要动代码”时只分析，文档整理也不顺带实现提案。六阶段计划仍待后续安排。
2. **主页和连接。** 主机树与配置只占主页，编辑、删除在右键菜单，切到内置终端或文件管理后使用全宽。保留双击连接、多选、删除确认、保存和取消。新建 SSH 首行是名称，省去标题、提示、分隔、备注和继承开关，保留具体认证、目录及会话参数。复制项、旧连接、协议模板各走原有分支。
3. **字体定稿。** 用户明确只要常用字体。SSH、Telnet 及协议默认设置共用非编辑下拉框，顺序固定为新宋体、Consolas、Cascadia Mono、Courier New、Lucida Console。无显式值用新宋体。旧值即使不在五项中也须原样显示和保存，除非用户主动更改。禁止恢复全量扫描、后台枚举、字体缓存或按安装数量扩展下拉列表。这条取代早期动态枚举说明。
4. **连接与安全。** 跳板机仅在设置中维护，无配置时下拉只有直连和跟随全局默认。找不到指定或默认跳板机时阻止连接。主密码可选，设置可查实际库位置。终端右键粘贴，保留多行粘贴确认。RDP 当前使用外部 mstsc，凭据由系统询问。
5. **文件管理。** 保持左本地右远程、可调分隔、目录优先。每台 SSH 有独立默认本地及远程路径，空值回到桌面及家目录。全局本地收藏与逐主机远程收藏分开。“编辑”和“自定义编辑”并列，分别用系统动作及本次选定程序，保存后回传。区分关闭标签、托盘隐藏和真正退出。
6. **交付。** JDK 8 下保留可运行 JAR 与包含依赖的 ZIP。本机合并前的构建采用外置依赖，单独复制主 JAR 不足以运行。12 月 21 日另一台机器已实现独立的单文件 JAR 交付。

### 26.4 禁止操作与未完成任务的约束

- **原库与敏感信息。** 禁止直接覆盖或改写原版库、错密或损坏后重建库、删除锁文件强开库。跨格式变更需提供迁移程序、字段映射、备份、对账和回滚，从只读副本验证。客户端只在认证和本地保护所需范围使用凭据，禁止在源码、日志、截图、命令行、RDP 临时文件或提交中暴露真实口令、私钥和解密数据。
- **协议和并发。** 禁止跳过主机指纹、隐式直连、自动接受变更、断线后盲目重放修改。禁止在 JavaFX 事件线程做长耗时 I/O、字体探测或阻塞等待依赖界面回调的线程。同一 SFTP 通道串行，界面更新回到 JavaFX 线程。禁止以删除远程原件换取改名成功。保留失败副本并明确提示未回传状态。
- **兼容与测试。** 使用含 JavaFX、WebKit 的 JDK 8，编译指定 `-encoding UTF-8 -source 8 -target 8`。禁止无依据新增或升级依赖、绕过 SHA-256、改用在线终端资源。测试使用临时库和回环服务，不拿真实用户服务器做破坏性验证。RDP 要区分配置生成、外部启动、内嵌控制和真机协商；本机测试不得替代真机结论。
- **文本和版本控制。** 三份根记录只追加，原字节和首个 BOM 均保留。历史第 18 节的体积目标在本轮追加前已经超出，不得据此截断、删节或重写历史。Java 文本严格 UTF-8 无 BOM，Git 中为 LF。Windows 检出可能为 CRLF，按实际字节核验。禁止将构建目录、下载缓存、测试截图、临时探针、连接库和锁文件加入提交。推送先核对远端，不强推，不覆盖他人修改。

## 27. Java 终端卡顿与中文输入法首字母修复（2026-12-21）

本节续接 §24–§26，记录本地 `358d133` 与 `origin/master` `bb5a072` 合并后的 Java 8 终端修复。§25 记录的两项“未解决”由本节取代；真机对照仍按 §24.4 与 §26.3 验收。以下路径相对 `java8/`。

### 27.1 两项修复

| 问题 | 根因 | 修复 |
|---|---|---|
| 直连 22、直连 F5 与经 F5 跳转时的首次连接、vi、翻页、退出均感觉轻微卡顿 | `bb5a072` 将 xterm 4.19 的首次写入从 `setTimeout` 换成 `queueMicrotask`；JavaFX 8 WebKit 可能迟迟不执行微任务，首批输出不能及时解析。xterm 默认还要等定时器和动画帧 | `build.ps1` 不再使用微任务：按原顺序写入 `_pendingData/_writeBuffer/_callbacks`，写入后若 `_writeBuffer.length === 1`，就在当前 JavaFX 回合直接调用 `_innerWrite()`；保留 xterm 长任务 12 ms 让步和异步解析续接。`terminal.html` 删除 `queueMicrotask` 兼容补丁；`display()` 的写入回调在距上次主动刷新至少 16 ms 时提前 `_innerRefresh()`，合并连续突发，`W` 放 `finally` |
| vi 中 `/测试` 总显示为 `/c测试` | JavaFX WebKit 在 `compositionstart` 前把拼音首字母（`c`）作为普通字母 `keydown` 派发，xterm 立即发送；随后输入法提交“测试” | `terminal.html` 的 `attachCustomKeyEventHandler` 对无 Ctrl/Alt/Meta 的 ASCII 字母 `keydown` 返回 `false`：不发送、不阻止默认；等到 `keypress` 或输入法提交/input 再发送。Ctrl/Alt/Meta 组合、大小写、JavaFX 过滤层的 `Ctrl+L`（U+000C）和粘贴保持原行为。另设 `.xterm-helper-textarea` 最小 1×1 像素，避免 JavaFX 8 零尺寸元素不获焦点 |

- 调度替换依赖 xterm bundle 的精确字符串和 `Unexpected xterm write scheduler` 断言，包装函数仍为 49 处；升级 xterm 前必须重新核对。禁止改回首写 `setTimeout` 或 `queueMicrotask` 的调度。
- 修复绑定 xterm.js 4.19.0 私有接口（WriteBuffer、`_renderDebouncer/_innerRefresh`、Canvas 层）。升级后重跑常规检查与 `--latency`，覆盖中文、英文、大小写、`Ctrl+L`、选区、粘贴、长输出、Canvas 失效回退和 DOM 渲染。
- 常规检查新增 `Checks.checkComposition`：模拟 `keydown('c') → compositionstart/update/end` 后输入必须恰为 `/测试`，再验证普通 `c`、JavaFX 大小写 `c/C`、`Ctrl+L`、粘贴、选区、Canvas 异常回退。测试用 `window.queueMicrotask=function(){}` 模拟旧 WebKit 微任务不可用。

### 27.2 本机验证（2026-12-21，JDK 8u181 / JavaFX 8.0.181-b12，`D:\jdk1.8`）

- `build.ps1 -Test -Package -Standalone` 退出 0：Windows DPAPI and optional password OK；Vault, profile, RDP and filename checks OK；Telnet loopback OK；Terminal OK 72x18；New SSH form and existing profile OK；Workspace OK。
- `python -B -X utf8 test\loopback.py` 退出 0：SSH、主机指纹、跳板机与 SFTP 往返 OK；SFTP UI 与 SSH UI OK；`Ctrl+L` 与 PTY 尺寸 OK；`Ordered output OK: 95179 chars, 4 batches`。
- `--keepalive` 退出 0：Windows TCP keepalive 15s/3s and reset OK；SSH 心跳直连目标 15.1 秒、跳板机 15.1 秒、隧道内目标 15.0 秒；SSH/跳板/SFTP 与界面检查通过。
- `--latency` 退出 0：创建到 `remote-ready`（100 ms 轮询）直连 1106 ms、跳板 256 ms（直连先跑，跳板同进程预热）；输入到页面收到数据/触发绘制回调的 11 次中位数（模拟列表/打开文件/半屏翻页/退出备用屏幕）直连 2/5、2/3、1/3、2/5 ms，经跳板 2/6、2/4、2/3、2/5 ms。
- 隔离数据目录直接启动 `SimpleRemote-Standalone.jar` 10 秒存活，关闭主窗后退出码 0；JAR 已包含新的 `terminal.html` 与 `xterm-es5.js`，且不含测试类。
- 上述均为本机回环或模拟事件结果，不覆盖真实 F5、真实 Shell/vi、用户输入法、企业网络和桌面合成。

### 27.3 交付产物（2026-12-21 21:34）

| 文件 | 字节数 | SHA-256 |
|---|---|---|
| `build/SimpleRemote-Standalone.jar` | 11,996,416 | `EA3B0E4ED0DED652FD28614D808C2D6BDBB5AB54FE1C9B51F38B70E33A86BEE1` |
| `build/SimpleRemote-JDK8.jar` | 202,862 | `94130B9B1500B07C88F68DF3FF5DC6509E5DBCA52D240EABBE6CB301BA8907E1` |
| `build/SimpleRemote-JDK8.zip` | 12,010,842 | `750026D9D0525EC5A1D66EF4AB3CB2D29E0B478573CCF83891A57BE12D86B36B` |

- 交付方式仍为单个 `SimpleRemote-Standalone.jar`；ZIP 保留普通 JAR、lib 与 run.cmd。真机待验：直连 SSH 22、直连 F5、经 F5 跳转的首次连接、`ls`、vi、`Ctrl+D`、`:q!`、`Ctrl+L`，实际输入法中的 `/测试`、英文、大小写、退格、取消、粘贴，以及 8u101 的图标、缩放、托盘与长连接。用户验收前不得宣称现场问题已确认解决。

## 28. Java 中文输入 `/c测试` 的最终定位与修复（2026-12-21 复测）

§27.1 的输入法根因分析不完整：它依据合成的 `keydown('c')` 事件，假定 JavaFX WebView 的 DOM 事件带 `key` 属性；真实 Microsoft 拼音注入显示实际事件完全不同。§27.1 的输入法部分由本节取代；§27.1 的调度修复、其余验证与 §27.3 的旧包数字属于上一轮。以下 Markdown 链接相对仓库根目录。

### 28.1 真实事件与根因

- 本机 JDK 8u181 / JavaFX 8.0.181-b12，用 Win32 `keybd_event` 向实际 `Screen` / `terminal.html` 注入 `/`、`ceshi`、空格，同时记录 DOM 与 `onData`。
  - 组合开始时的 keydown 为 `keyCode=0`、`which=0`、`charCode=0`，DOM 没有 `key` 属性（序列化时不出现该字段），随后是 `compositionstart`、`compositionupdate`、`input(insertCompositionText)`，没有 `keypress`。keyup 才带原字母 keyCode 且 `isComposing=true`。
  - 第二个拼音字母再次触发 `keydown(keyCode=0, isComposing=true)`。xterm 4.19 的 `CompositionHelper.keydown` 对组合中的 keydown 只在 keyCode 为 229/16/17/18 时跳过；其他 keyCode（这里是 0）会调用 `_finalizeComposition(false)`，把当前中间文本 `c` 作为数据发出。随后 `compositionend` 正常提交 `测试`，于是后台依次收到 `c`、`测试`，对应现场的 `/c测试`。
  - §27 加的 `/^[a-zA-Z]$/.test(e.key)` 过滤在真实 JavaFX DOM 中因没有 `key` 属性而从未命中。`queueMicrotask` 调度和零尺寸 textarea 与该问题无关（后者影响键盘焦点）。不能从 `compositionstart` 标志判断首个 keydown：问题出在组合过程中的 keydown 触发 xterm 提前结束组合。
  - 中文标点模式下 `/` 会被 Microsoft 拼音提交成 `、`；这是输入法自身行为，不属于本问题。复测时应使用英文标点或接受 `/` 与 `、` 的输入法差异。

### 28.2 修复

- [java8/resources/terminal.html](java8/resources/terminal.html)：`attachCustomKeyEventHandler` 在 `keydown` 时，`keyCode===0` 直接返回 false；无 Ctrl/Alt/Meta 的 ASCII 字母 keyCode 65–90 也返回 false，等 `keypress` 或输入法提交/input 再发送；其余按键原样处理。不要改回只判断 `e.key`，也不要删掉 `keyCode===0` 分支。
- [java8/test/Checks.java](java8/test/Checks.java) 的 `checkComposition` 按真实顺序模拟：`term.paste('/')` 后，发送不带 `key` 属性的 `keyCode=0` keydown、`compositionstart`/`compositionupdate('c')`，等待 10 ms 再发送第二个 keyCode 0 keydown、`compositionupdate('ce')`，再等待后 `compositionend('测试')`；断言输入恰为 `/测试`。修复前该顺序会得到 `/c测试`。合成事件必须不带 `key` 属性并用定时器分开，否则测不到 xterm 的中间组合状态。
- 组合/input 事件仍交给 xterm；`Ctrl+L`、方向键、功能键、编辑键、粘贴和大小写输入保持原行为。

### 28.3 验证与产物

- 2026-12-21 本机：`build.ps1 -Test` 退出 0；`loopback.py` 退出 0（SSH/跳板/SFTP/UI、`Ctrl+L`、PTY 尺寸、`Ordered output OK: 95179 chars, 4 batches`）；`loopback.py --latency` 退出 0（本次创建 1517/2317 ms，输入到达/绘制直连 2/7、2/5、2/4、2/6，经跳板 2/6、2/4、2/4、2/6）。创建耗时受当时桌面负载影响，不能和上一轮直接比较。
- 真实 Microsoft 拼音注入的实际 `Screen`：修复前后台数据为空、`c`、`测试`；修复后为 `、`、`测试`，没有中间 `c`（`、` 来自 `/` 的中文标点转换）。只在本机 8u181 验证，目标机 8u101 和用户输入法仍待用户复验。
- 产物（2026-12-21 21:48–21:49）：
  - `java8/build/SimpleRemote-JDK8.jar` 203,013 B，SHA-256 `4455CB2169F5892DD126397E724DD0273292EDEC04D690592E663CA8EF8A46ED`。
  - `java8/build/SimpleRemote-JDK8.zip` 12,011,421 B，SHA-256 `A3B7DC1F200BACD0EA4717FCC43C329DFE4092330865F558F8A8851738168464`。
  - `java8/build/SimpleRemote-Standalone-fix.jar` 11,996,567 B，SHA-256 `78A2710D37445A6587E07BC1651D85AC346BB7657175A6790453D4301C1756CD`；隔离数据目录启动 8 秒存活，关闭主窗退出码 0。
  - 标准名 `java8/build/SimpleRemote-Standalone.jar` 在本次构建时被用户正在运行的旧实例占用，仍是 21:34 的版本（11,996,416 B，SHA-256 `EA3B0E4ED0DED652FD28614D808C2D6BDBB5AB54FE1C9B51F38B70E33A86BEE1`），不应继续使用。关闭旧实例后应把 `-fix` 包覆盖到标准名，或重新执行 `build.ps1 -Standalone`。
- 仍在合并中（HEAD=`358d133`，MERGE_HEAD=`bb5a072`，7 个索引未合并文件已解决但未 `git add`）；本轮未提交、未推送。

### 28.4 补记：标准包与 vi 中文乱码（2026-12-21 晚）

- 旧实例关闭后，`java8/build/SimpleRemote-Standalone.jar` 已解锁并被修复版覆盖（11,996,567 B，SHA-256 `78A2710D37445A6587E07BC1651D85AC346BB7657175A6790453D4301C1756CD`），标准名现与 `SimpleRemote-Standalone-fix.jar` 相同；§28.3 的“标准名为旧包”说明失效。
- 用户随后报告在 vi 中输入 `/测试` 后中文乱码。只读复制本地连接库副本检查该 SSH 连接的非敏感设置：`encoding=UTF-8`、`font=新宋体`、`size=15`。本机用同一 JavaFX 8u181、新宋体 15 号直接渲染 `/测试` 与中文行正常，未发现客户端字符集或字形渲染异常；待确认服务端 `LANG`/`locale` 与 vim 的 `encoding`/`termencoding`。排查建议已写入 `java8/README.md`（客户端字符集匹配服务端、GBK/GB2312 选 GB18030、vi 需 UTF-8 locale/encoding、区分字体与编码）。临时库副本和探针已删除。

### 28.5 补记：vi 中文乱码的服务端证据（2026-12-21 晚）

- 用户提供的服务端输出：`LANG=`、`LC_ALL=`、`LC_CTYPE="POSIX"`，`printf '测试\n'` 显示正常。客户端连接字符集为 UTF-8；既然 shell 输出正常，客户端与 SSH 的 UTF-8 收发和渲染正常，问题在 vim 以 `latin1` 启动（C/POSIX locale 下的默认）处理 UTF-8 输入时产生乱码。
- 建议（未由本机代执行服务端修改）：先用 `locale -a | grep -iE 'utf-?8'` 确认可用 locale；`export LANG=C.UTF-8`（或 `zh_CN.UTF-8`）后重开 vi，确认 `:set encoding?` 为 `utf-8`；必要时在 `~/.vimrc` 加 `set encoding=utf-8`、`set termencoding=utf-8`、`set fileencodings=utf-8,gb18030,big5`。若容器没有 UTF-8 locale，可安装 locale 或在 vim 配置里强制 UTF-8 encoding（需 vim 支持 multi_byte）。客户端保持 UTF-8，不要改成 GB18030。

## 29. 当前对话最终交接（DeepSeek 整理，2026-12-21）

> 本节由 DeepSeek（AI 编码代理）根据 2026-12-21 当前对话整理并追加；前文和历史字节未改。性能修复代码由上一轮代理完成，DeepSeek 本轮负责复核、重跑测试和重新打包；`/c测试` 的最终定位与修复、vi 中文乱码定位、文档整理及本次 git 提交/推送由 DeepSeek 执行。若工作区注入时本文件被截断，请直接打开本文件末尾 §29。

### 29.1 技术栈与版本（当前项目核对）

| 层次 | 技术/依赖 | 版本或说明 |
|---|---|---|
| 原版桌面 | Windows / .NET / C# | .NET Framework 4.5；C# 由 VS2019 Build Tools 内置 Roslyn，LangVersion 7.3；MSBuild 16.11.2.50704；Microsoft.NETFramework.ReferenceAssemblies.net45 1.0.3 |
| 原版 UI | WPF | MahApps.Metro 1.6.0.0；Dragablz/Dockablz、gong-wpf-dragdrop、Hardcodet NotifyIcon.Wpf、ToastNotifications 源码内嵌（未确认独立上游版本） |
| 原版数据与协议 | LiteDB / SSH.NET / MemoryModule / 定制 PuTTY | LiteDB 4.1.4.0；SSH.NET (Renci.SshNet) 2020.0.2；MemoryModule 1.0.0.2；定制 PuTTY x86/x64（版本未确认）；MSTSCLib 与 AxMSTSCLib 类型库 1.0（由客户端 7/9 生成）；SharpZipLib 文件版本 1.1.0.145 |
| 原版织入 | Costura.Fody / Fody | 主程序 Costura.Fody 3.3.3、Fody 4.2.1；AutoUpdate Costura.Fody 3.3.2、Fody 4.0.2（两套版本不同，都要还原） |
| Java 运行 | JDK / JavaFX | 本次本机验证 Oracle JDK 1.8.0_181 / JRE 8u181、JavaFX 8.0.181-b12、class 主版本 52；历史记录另有 8u321、8u202；目标 8u101 尚待真机。用户当前运行实例用 `D:\jdk1.8\java\bin\javaw.exe`（同为 8u181） |
| Java 构建 | PowerShell / javac / jar | Windows PowerShell 5.1；`java8/build.ps1` 用 curl.exe 8.13 下载依赖并逐项核对 SHA-256；javac 用 `-encoding UTF-8 -source 8 -target 8`；无 Maven/Gradle/npm/dotnet |
| Java 协议与加密 | JSch / BouncyCastle / Commons Net / Commons IO | com.github.mwiede JSch 2.28.9；BouncyCastle bcprov-jdk18on 1.87；Commons Net 3.12.0；Commons IO 2.20.0 |
| Java 原生互操作 | JNA / JNA Platform | 5.17.0 / 5.17.0；用于 Windows DPAPI、Socket 保活等 |
| Java 终端前端 | JavaFX WebView/WebKit + xterm.js + core-js | JavaFX WebView/WebKit 随 JDK；xterm.js 4.19.0（WebJar 本地加载）；core-js-bundle 3.49.0；xterm 的 49 个包装箭头函数在构建时转为 ES5，写入调度由 build.ps1 精确注入 |
| Java 运行时依赖 | dependencies.txt 锁定的八项 | 上列四项加 xterm、core-js、JNA、JNA Platform；每项带 SHA-256；下载到 `java8/lib/`，该目录被 `.gitignore` 忽略、不入库；版本和哈希以 `java8/dependencies.txt` 为准 |
| 测试工具 | Python / AsyncSSH | 本次 Python 3.13.3（历史记录 3.13.8）；AsyncSSH 2.24.2；`java8/test-lib/` 中还有 cryptography 51.0.1、cffi 2.1.1、pycparser 3.12、typing_extensions 4.16.0；只用于本机 127.0.0.1 回环，不随产品发布 |
| 存储格式 | WPF LiteDB / Java Vault | Java Vault 头 0x53524a01–04；当前 03 为主密码、04 为当前 Windows 用户 DPAPI；AES-128-GCM、12 字节 IV、128 位认证标签；主密码 PBKDF2WithHmacSHA256 600000 次、16 字节随机盐；自动模式用 DPAPI 包装 16 字节随机密钥；旧 01/02 为 AES-256，需兼容；应用无独立 HTTP/REST 后端或数据库服务 |

### 29.2 命名规范（按项目实际规范，不是通用示例）

用户给出的 kebab-case / PascalCase / camelCase 是通用示例；本项目必须按下面实际约定执行。C# 和 Java 源文件都不是 kebab-case，只有 CSS 类、少量资源和脚本文件使用小写/短横线。

- **C# / WPF**：文件 PascalCase 且与主类型同名（`DatabaseServices.cs`），XAML 与 `.xaml.cs` 成对（`RemoteControl_file.xaml`）；命名空间 `SimpleRemote.<目录>`；类/结构/枚举 PascalCase，接口 `I` 前缀；方法、属性 PascalCase（`GetRemoteTree()`、`BuildLoadArgument()`）；私有字段 `_camelCase`（`_putty`、`_sftpLock`）；局部变量和参数 camelCase；常量为 UPPER_SNAKE（选项型）或 PascalCase；事件/委托 `OnXxx`、`XxxEvent`/`XxxHandler`；XAML `x:Name` 用 `PART_` 或 `控件类型_PascalCase`（`PART_Noice`、`TextBox_Password`）；数据库集合首字母大写或 `Setting_<协议>`（`RemoteLink`、`Setting_ssh`、`Setting_local`）；4 空格、Allman 大括号、`using` 置顶、中文注释。
- **Java**：包名全小写 `remote`；文件名 PascalCase 并与主类型同名（`Main.java`、`Browser.java`、`standalone/Launcher.java`）；类/内部类型 PascalCase，保留既有缩写 `UI`、`Rdp`；方法、实例字段、参数、局部变量 lowerCamelCase（`showWorkspace`、`lastRead`、`initialDirectory`、`keyInfo`）；常量 UPPER_SNAKE_CASE（`MAX_PENDING`、`OPTIONS`）；4 空格，左花括号同行。
- **Java 资源、页面和脚本**：固定资源名小写（`terminal.html`、`style.css`、`commands.txt`、`xterm-es5.js`、`logo-32.png`）；CSS 类 kebab-case（`profile-form`）；DOM/JavaFX ID、JS 函数和变量 lowerCamelCase（`terminalFont`、`localDir`、`batchText`、`init`、`display`）。入口保留 `build.ps1`、`run.cmd`、`dependencies.txt`；PowerShell 参数 `-Package`、`-Standalone`、`-Test`、`-Run`、`-Jdk`，变量 `$startWrite`；环境变量大写（`JDK8_HOME`、`SR_TEST_PORT`、`SR_LATENCY_JUMP_PIN`）。
- **测试**：Java 测试类 PascalCase（`Checks`、`ProtocolChecks`、`LatencyChecks`）；Python `loopback.py` 函数 snake_case、类 PascalCase。测试源也与源码同为 UTF-8 编译。
- **数据键**：`item.<id>.<field>`、`defaults.<协议>.<field>`、`key.<endpoint>`、`defaultJump`、`local`；字段 lowerCamelCase；协议值 `SSH`/`Telnet`/`RDP`/`目录`/`跳板机`。保留旧字段和 UUID 引用，不随意改名。
- **固定名称/目录**：磁盘目录仍为 `SimoleRemote`、命名空间仍为 `SimpleRemote.*`；嵌入资源契约 `SimpleRemote.Lib.{名}.dll.Compress`。禁止“修正”拼写或破坏契约。
- **编码与文档**：根三件套 `CLAUDE.md`、`progress.txt`、`lessons.md` 只追加，保留首个 UTF-8 BOM 和旧字节；C#/XAML/.csproj 为 UTF-8 带 BOM；Java 源码、测试、`java8/README.md`、`PORTING.md` 为 UTF-8 无 BOM、Git 中 LF；`SimoleRemote/更新日志.log` 是 UTF-16LE。工作区检出换行可能因 autocrlf 呈 CRLF，按实际字节核验，不为消除 Git 警告批量改写历史。

### 29.3 绝对禁止的操作

1. **数据与秘密**：不改数据库/连接库字段、集合或格式而不写迁移并验证回滚；不改原版 `RemoteItems.db` 种子库；不覆盖、重建、截断用户连接库；不在源码、日志、异常文本、命令行、RDP 临时文件、截图或提交中放真实口令、私钥、解密内容或会话正文；客户端只处理本地认证和必要范围的数据。临时诊断副本必须删除。
2. **依赖与兼容**：不引入锁定依赖之外的第三方包/二进制；不升级版本或绕过 `dependencies.txt` 的 SHA-256；不引入高于 Java 8 的字节码或依赖；不用 dotnet/Maven/Gradle/npm 构建；不改 `Lib\*.Compress` 字节或文件名；不使用在线终端资源。
3. **终端和协议安全**：不跳过主机密钥验证；不允许“跳板机不可用时静默直连”；不自动发送按键、命令或伪造输入；不使用 `AttachThreadInput`；不盲发模拟按键；断线后不盲目重放写操作；上传成功落地前不删除远端原件；SFTP 单通道串行；界面更新只回 JavaFX 线程；不改键鼠/剪贴板为不可控的输入注入。
4. **服务端与用户环境**：不代用户直接修改服务端 locale、vim 配置、sshd 配置、TMOUT 或系统设置，只提供命令/建议；不拿用户真实服务器做破坏性测试；不清理 `C:\ProgramData\SimpleRemote\`、用户 vault、锁文件、注册表 PuTTY 会话或真实临时文件；不强制结束用户正在运行的旧实例，不强行覆盖其已锁定的 JAR。
5. **编码设置**：不把客户端默认字符集从 UTF-8 改为 GB18030 来掩盖服务端 locale 问题；不通过改字体“解决”编码；不静默改动已保存的连接设置；服务端为 GBK/GB2312 时才使用客户端 GB18030。客户端字符集选项保持 UTF-8、GB18030、Big5、ISO-8859-1。
6. **需求范围**：不加无关功能、不做无关重构（如合并 `RemoteTabControl`/`RemoteWinControl`）；不恢复已移除的终端右键菜单、在线更新检查、关于页删除项；不修改原版原生 ABI 和 `Putty.Settings` 字段顺序。
7. **文档与编码**：不改写、截断或重编码既有根记录；只追加，保留首个 BOM 和旧字节；不因 Git 警告整体转换换行；文档写完必须严格 UTF-8 解码且 U+FFFD=0，保留首个 BOM、无中间 BOM；输出必须中文，防止乱码。禁止用默认代码页或 PowerShell 重定向写文档。
8. **验证与结论**：不用伪造 `key` 属性的合成事件当作真实 IME 验证；不把本机回环/模拟事件说成真实 F5、真实服务器、8u101 或用户输入法验收；不伪造测试通过；不能把“修好”写在文档里却没有实测证据。历史错误结论只能追加更正，不能悄悄改写。
9. **Git**：不强推、不覆盖他人提交、不提交 `bin/`、`obj/`、`packages/`、`dist/`、`java8/build/`、`java8/lib/`、`java8/test-lib/`、用户 vault/锁、截图、临时探针；提交前检查暂存文件和敏感信息。当前用户已明确授权本轮提交并推送，此授权仅限本轮工作，不得扩大到无关文件或强推。
10. **其他项目红线**：不改磁盘目录拼写或命名空间；不把 `COMReference` 临时绕过留在 csproj；不用 `git checkout --` 还原 csproj；不在 UI 线程同步阻塞等 PuTTY 回调；不把多字节敏感数据交给不需要它的组件。

完整既有禁令见 §14；终端、文件、代理、退出等实现约束见 §7、§22–§28。

### 29.4 本次未完成任务的约束规则

- **中文与编码**：所有面向用户的回复、UI 文案、注释、文档都用中文；每次追加根记录后必须验证旧前缀哈希、首个 BOM、无中间 BOM、无 U+FFFD、UTF-8 可严格解码，并保持当前 CRLF。Java 工程文本保持 UTF-8 无 BOM、Git LF。当前 `CLAUDE.md` 超过 65536 B 是历史事实，禁止因此截断；后续请直接读文件末尾 §29。
- **改动范围**：只改与当前问题相关的代码/测试/文档；保留用户既有修改；不重做或重构无关模块；不把诊断临时文件、第三方下载或测试数据带进仓库。
- **接口/编码调用约束**：WPF 走 `DatabaseServices` 封装；SFTP 必须 `lock (_sftpLock)` 并在锁内调用 `EnsureRemoteLocked()`；Putty 只能用 `Native/Putty.cs` 的 8 个委托；先停转发器再断隧道；Java 配置变更走 `Vault.update`，连接前做 `Profile.validate`/`effective`/`jump`；Java 终端数据按连接字符集编码/解码，默认始终 UTF-8；`build.ps1` 是唯一构建入口，禁止使用 dotnet。
- **测试约束**：每次改代码后从 `java8/` 执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test`，必要时再执行 `python -B -X utf8 test\loopback.py`、`--keepalive`、`--latency`；使用隔离 vault、临时目录、127.0.0.1 回环，不接触真实凭据；区分本机回环与真机验收结果；不能伪造通过。
- **服务端变更**：只给用户命令，不代执行；本次已给出 `locale -a`、`export LANG=C.UTF-8`、`vi` 的 `encoding` 检查/设置步骤；用户确认前，“vim 中文乱码”仍未完成现场修复。
- **客户端字符集**：保持 UTF-8；GBK/GB2312 服务端才改 GB18030。字体（新宋体）只负责字形，不改编码。
- **运行进程**：保留用户运行中的简单远程实例和 vault；标准 JAR 被占用时不能强行覆盖，必须等其关闭或使用新文件名并告知用户；不要把用户正在使用的连接库用于自动测试。
- **提交与推送**：用户已明确要求“提交所有工作到远程仓库”。提交前核对合并冲突已解、工作区无未暂存的源码/文档、暂存区不含敏感信息和构建产物；合并 `origin/master` 后用普通推送，不强推；推送后核对 `git ls-remote` 实际远端 SHA。本轮实际提交/推送结果以 git 历史和远端查询为准。

### 29.5 当前验证证据与产物

- 2026-12-21 本机（JDK 8u181 / JavaFX 8.0.181-b12）：
  - `build.ps1 -Test -Package` 退出 0：Windows DPAPI and optional password OK；Vault, profile, RDP and filename checks OK；Telnet loopback OK；Terminal OK 72x18；New SSH form and existing profile OK；Workspace OK。
  - `loopback.py` 退出 0：SSH/主机指纹/跳板/SFTP 往返 OK；SFTP UI 与 SSH UI OK；Ctrl+L、PTY 118x28 与 93x27；`Ordered output OK: 95179 chars, 4 batches`。
  - `loopback.py --keepalive` 退出 0：TCP 15s/3s 与重置 OK；SSH 心跳 15.1/15.1/15.0 秒。
  - `loopback.py --latency` 最新：创建到 remote-ready 直连 1517 ms、跳板 2317 ms（受桌面负载影响）；输入到达/绘制中位数直连 2/7、2/5、2/4、2/6 ms，经跳板 2/6、2/4、2/4、2/6 ms。
  - 真实 Microsoft 拼音注入实际 `Screen`：修复前 onData 出现空、`c`、`测试`；修复后为 `、`、`测试`（无中间 `c`；`、` 是中文标点模式对 `/` 的转换）。用新宋体 15 号直接渲染 `/测试` 和中文行正常，排除了客户端字形/编码问题。
  - 用户服务端实测：`LANG=`、`LC_ALL=`、`LC_CTYPE="POSIX"`，shell `printf '测试\n'` 正常；定位为 vim 以 latin1 启动；服务端修改尚未由用户确认。
- 产物（2026-12-21 21:48–21:49；运行代码在后续只改文档，未改字节码/资源）：
  - `java8/build/SimpleRemote-Standalone.jar` 11,996,567 B，SHA-256 `78A2710D37445A6587E07BC1651D85AC346BB7657175A6790453D4301C1756CD`（与 `SimpleRemote-Standalone-fix.jar` 相同；标准名已覆盖为修复版）。
  - `java8/build/SimpleRemote-JDK8.jar` 203,013 B，SHA-256 `4455CB2169F5892DD126397E724DD0273292EDEC04D690592E663CA8EF8A46ED`。
  - `java8/build/SimpleRemote-JDK8.zip` 12,011,421 B，SHA-256 `A3B7DC1F200BACD0EA4717FCC43C329DFE4092330865F558F8A8851738168464`；该 ZIP 构建时间早于最后一次 README/PORTING 补充，若分发 ZIP 需重新执行 `build.ps1 -Package`。
- 上述为 DeepSeek 本轮复核的数据；性能修复代码的作者是上一轮代理，DeepSeek 重新验证并打包，没有把该性能代码归功于自己。`/c测试` 的最终修复和本轮文档/提交由 DeepSeek 完成。

### 29.6 当前中断点与待用户确认

- **源码/文档**：本轮改动已完成，处于可提交状态（合并已解冲突、全部相关源码/文档待暂存提交）。DeepSeek 已按用户授权执行提交并尝试推送；实际结果见后续 git 命令与远端。
- **待用户 P0-1**：根据服务端 `locale -a` 结果选择 UTF-8 locale，执行 `export LANG=C.UTF-8`（或已安装的 `zh_CN.UTF-8`/`en_US.UTF-8`），退出并重开 vi，确认 `:set encoding?` 为 `utf-8`，在 vi 中验证 `/测试`。若没有可用 locale，可在 `~/.vimrc` 增加 `set encoding=utf-8`、`set termencoding=utf-8`、`set fileencodings=utf-8,gb18030,big5`（vim 需 `+multi_byte`）。
- **待用户 P0-2**：在目标机/目标 JRE（记录为 8u101，本机当前 8u181）用修复版单文件 JAR 对照 WPF EXE 复验直连 SSH 22、直连 F5、经 F5 跳转的首次连接、ls、vi、Ctrl+D、:q!、Ctrl+L，以及真实输入法的 `/测试`、英文、大小写、退格、取消和粘贴，确认中文不再多字母且速度满意。
- **待用户 P0-3**：vi 中文乱码当前只定位到服务端 locale/vim latin1，尚未由用户执行服务端命令并反馈；客户端编码保持 UTF-8，不需要改客户端。
- **其他未完成**：目标 8u101 的图标/缩放/托盘/长时间空闲验证；早期移植待办仍按 JAVA8 PORTING 与历史记录单独跟踪，不在本轮改动范围。
