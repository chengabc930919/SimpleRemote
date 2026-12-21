# SimpleRemote · Java 8 桌面版

这是与 WPF 版并列的 Windows 桌面应用。JavaFX 负责界面，SSH、Telnet 和 SFTP 都由 Java 进程建立连接。RDP 打开 Windows 远程桌面客户端。详细的功能对照见 [PORTING.md](PORTING.md)。

## 运行

建议使用带 JavaFX 和 WebKit 的 64 位 JDK 8，例如 Oracle JDK 8u321。普通不带 JavaFX 的 OpenJDK 8 无法直接启动。若有多套 Java，请先将 JDK8_HOME 设置到 JDK 8 安装根目录。

单文件版只需复制 SimpleRemote-Standalone.jar，在其所在目录执行 `java -jar .\SimpleRemote-Standalone.jar`。启动时会将内置依赖解压到系统临时目录。自行构建单文件版可在源码目录执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Standalone`，产物位于 build 目录。

构建需要 Windows 的 PresentationCore 和源码中的 `../SimoleRemote/Icon/Logo.ico`。构建脚本从原版图标提取六种尺寸，窗口、任务栏和托盘从包内加载，运行时无需另带 ICO。资源管理器中的 JAR 文件图标由系统文件关联决定。

也可在本目录双击 run.cmd，或从 PowerShell 执行以下命令。

~~~powershell
Set-Location -LiteralPath 'D:\codex\simpleremote\SimpleRemote\java8'
$env:JDK8_HOME = 'C:\Program Files\Java\jdk1.8.0_321'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Run
~~~

源码首次构建需要 curl.exe 从 Maven Central 下载 dependencies.txt 中锁定的依赖。后续构建使用本地校验通过的 lib 目录。ZIP 版须同时保留 build\SimpleRemote-JDK8.jar、lib 目录和 run.cmd。修改源码后请重新运行 build.ps1。

新建库默认直接打开。机器、目录、跳板机、已信任主机和偏好保存在 %USERPROFILE%\.simpleremote8\connections.vault。可在「主页 → 设置 → 常规 → 连接库位置」复制实际路径。旁边的 .lock 只用于防止两个实例同时写入。

「启动保护」可设置、更改或取消主密码。旧版 Java 库保留原密码，先用原密码解锁，再在设置中取消即可。更改和取消需验证原密码，操作立即生效。不要删除旧库来跳过密码。原版 WPF 的 LiteDB 与 PuTTY 注册表未自动导入。

两种模式均使用 AES-128-GCM。旧版 AES-256-GCM 库首次成功解锁后会自动转换，旧程序无法读取转换后的库。请先备份旧库，并在支持 AES-256 的 Java 8 上用新版程序完成转换。

无主密码时，Windows DPAPI 保护随机密钥，同一 Windows 账户下的程序也可能解锁。跨电脑或账户迁移前，请先在原电脑设置主密码，退出后再复制连接库。主密码模式使用随机盐和 PBKDF2-HMAC-SHA256，遗忘密码无法恢复。可用以下参数指定数据目录。

~~~powershell
java "-Dremote.home=D:\RemoteData" -jar .\build\SimpleRemote-JDK8.jar
~~~

## 使用

- 主页左侧是主机树，右侧是配置。右键编辑或删除，修改后点保存或取消。双击打开会话，切换到终端或文件标签后主机树隐藏。F11 切换全屏。
- 在「设置 → SSH 跳板机」新增，右键可设为默认、编辑或删除。未添加时连接下拉框只有直连和跟随全局默认。选了跟随默认却未配置默认项时会阻止连接。
- SSH 和 Telnet 的终端字体可选新宋体（默认）、Consolas、Cascadia Mono、Courier New 和 Lucida Console。默认字号 18，深色背景为纯黑。打开表单时不扫描系统字体。已有配置保留原字体、字号和配色，直到手动更改。
- SSH 可分别设置默认本地目录和默认远程目录，留空使用桌面和远程家目录。本地常用目录在设置里全局维护，常用远程目录随主机保存。
- 为兼容较早的 JavaFX 8 WebKit，构建时将 xterm.js 4.19.0 的模块包装函数转换为 ES5，终端启动时自动加载内置的 core-js。若终端初始化失败，状态栏将显示失败步骤和 Java 版本。
- SSH 和 Telnet 优先使用 Canvas。等宽 ASCII 文本按同色连续片段绘制，宽字符和复杂样式交给 xterm。首批输出解析后尽快刷新，连续输出合并绘制。批量绘制失败时恢复 xterm 原绘制方法，Canvas 不可用时切换到 DOM。输出缓冲区满时暂缓读取，关闭标签会唤醒等待读取的线程。
- 中文输入法提交前不会把拼音首字母单独发送；普通英文字母、大小写、Ctrl 组合键和粘贴保持原行为。
- SSH 首次连接前请向管理员核对主机密钥指纹。指纹变化会阻止登录。核实服务器更换密钥后，可在设置中查看并忘记旧指纹。跳板机与目标各自校验，跳板机不可用时会报错。
- SSH 密码留空时连接前询问，私钥使用本地文件路径。Telnet 是明文协议，只在受信网络中使用。RDP 由系统提示凭据。
- 终端字符集应与服务器 locale 一致：默认 UTF-8；服务器使用 GBK/GB2312 时改用 GB18030 并重连。vi 中中文乱码时，还要检查服务器 `LANG`/`locale` 与 vim 的 `encoding`/`termencoding`；字母显示为方块只影响字形，不是编码问题。`LANG` 为空、`LC_CTYPE=POSIX` 时 vim 通常以 latin1 启动，中文输入会乱；先在服务端设置 UTF-8 locale（如 `export LANG=C.UTF-8` 或 `zh_CN.UTF-8`），必要时在 vim 配置中设置 `encoding=utf-8`。
- 选中 SSH 连接后点文件管理，或在标签右键打开。左侧是本地，右侧是服务器。用竖线分隔多个常用目录。上传或下载遇到同名目标时会询问，目录合并可能覆盖同名子文件。删除不可撤销。
- 远程“编辑”使用系统编辑动作，“自定义编辑”选择可执行文件。保持文件标签打开，保存后等待日志出现“已回传”。并发编辑只比较远端大小和秒级修改时间，不能可靠识别所有冲突。临时副本保留在日志给出的位置。敏感文件需要自行保管。
- 关闭标签停止对应会话。开启系统托盘后关闭主窗口会隐藏程序，请从托盘退出。系统远程桌面窗口独立运行。

## 保活与掉线诊断

SSH、SFTP 和 Telnet 在每条本机出站连接上开启 TCP 保活。Windows 版使用原版的 `SIO_KEEPALIVE_VALS`，空闲 15 秒开始探测，探测未获应答时每 3 秒重试。不修改系统注册表。若当前 Java 无法取得套接字句柄或 Windows 拒绝自定义间隔，程序会记录原因，继续使用可用的系统保活设置。

SSH 和 SFTP 另外使用 JSch 保活。连续 15 秒未读到数据时发送 SSH 请求，最多连续 3 次未获回应，下一次读超时后断开。跳板机会话和隧道内的目标 SSH 会话分别启用此机制。跳板机到目标的 TCP 连接由跳板机创建，本机无法设置该段 TCP 参数。Telnet 不发送额外字符。

查看 `%TEMP%\SimpleRemote8\proxy.log`（默认 Java 临时目录）可确认 TCP 设置是否应用。日志按协议、连接路径和本机端口区分连接，记录 EOF、连接重置、读超时次数、断开前双向空闲秒数等，达到 300 KiB 后在下次写入时重置。空闲秒数从 Socket 最后一次读写算起，包含 SSH 心跳流量，不代表键盘空闲时间。

保活用于减少防火墙和 NAT 空闲回收，无法阻止服务器主动结束会话。若恰好每 30 分钟断开，可在服务器 Shell 执行 `echo "$TMOUT"` 检查是否配置了 1800 秒输入超时。客户端不会自动输入按键或重放命令。

## 验证

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Package
~~~

常规检查使用临时连接库和本机 Telnet 回环端口，需要可用的 Windows 图形桌面。额外的 SSH、跳板机与 SFTP 集成检查使用 Python 3 和 AsyncSSH，只监听 127.0.0.1，测试凭据随机生成。Python 仅用于测试。

~~~powershell
python -m pip install --target test-lib "asyncssh==2.24.2"
python -B -X utf8 test\loopback.py
~~~

在支持读取 TCP 参数的 Windows 10 1709 及以上系统，可执行 `python -B -X utf8 test\loopback.py --keepalive`。测试会读取本机 Socket 的实际参数，模拟连接重置，并让直连 SSH 和经跳板机的 SFTP 分别空闲 17 秒，检查测试服务器是否收到心跳以及空闲后能否继续收发。

执行 `python -B -X utf8 test\loopback.py --latency` 可对照直连和跳板。每次先记录创建终端到发现 `remote-ready` 的时间，包含 WebView 初始化、建连和 100 毫秒轮询等待。直连先跑，跳板随后在同一进程运行，不能直接拿两次启动耗时判断网络快慢。

接下来的四组数值依次模拟目录列表、打开文件、半屏滚动和退出备用屏幕。每组为发送输入到输出抵达 display / 触发 onRender 的耗时中位数（毫秒，去掉首轮后各取 11 次）。此测试不包含实际 F5、远端命令耗时和桌面合成。升级 xterm 时须复核 build.ps1 的包装函数与写入调度、terminal.html 中的输入焦点、组合输入、内部绘制接口及回退路径。

## 依赖

JSch（mwiede 版，BSD）、Bouncy Castle（MIT 类许可）、Apache Commons Net 与 Commons IO（Apache-2.0）、xterm.js 与 core-js（MIT，WebJar）、JNA 与 JNA Platform（Apache-2.0 或 LGPL-2.1+）。各依赖以独立 JAR 保留。终端使用本地资源，无需访问在线页面。
