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
