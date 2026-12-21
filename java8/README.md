# SimpleRemote · Java 8 桌面版

这是与 WPF 版并列的 Windows 桌面应用。JavaFX 负责界面，SSH、Telnet 和 SFTP 都由 Java 进程建立连接。RDP 打开 Windows 远程桌面客户端。详细的功能对照见 [PORTING.md](PORTING.md)。

## 运行

建议使用带 JavaFX、WebKit、无限强度加密策略的 64 位 JDK 8，例如本机的 Oracle JDK 8u321。普通不带 JavaFX 的 OpenJDK 8 无法直接启动。若有多套 Java，请先将 JDK8_HOME 设置到 JDK 8 安装根目录。

在本目录双击 run.cmd，或从 PowerShell 执行以下命令。

~~~powershell
Set-Location -LiteralPath 'D:\codex\simpleremote\SimpleRemote\java8'
$env:JDK8_HOME = 'C:\Program Files\Java\jdk1.8.0_321'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Run
~~~

源码首次构建需要 curl.exe 从 Maven Central 下载 dependencies.txt 中锁定的依赖。后续构建使用本地校验通过的 lib 目录。运行包中须同时保留 build\SimpleRemote-JDK8.jar、lib 目录和 run.cmd。修改源码后请重新运行 build.ps1。

新建库默认直接打开。机器、目录、跳板机、已信任主机和偏好保存在 %USERPROFILE%\.simpleremote8\connections.vault。可在「主页 → 设置 → 常规 → 连接库位置」复制实际路径。旁边的 .lock 只用于防止两个实例同时写入。

「启动保护」可设置、更改或取消主密码。旧版 Java 库保留原密码，先用原密码解锁，再在设置中取消即可。更改和取消需验证原密码，操作立即生效。不要删除旧库来跳过密码。原版 WPF 的 LiteDB 与 PuTTY 注册表未自动导入。

两种模式均使用 AES-256-GCM。无主密码时，Windows DPAPI 保护随机密钥，同一 Windows 账户下的程序也可能解锁。跨电脑或账户迁移前，请先在原电脑设置主密码，退出后再复制连接库。主密码模式使用随机盐和 PBKDF2-HMAC-SHA256，遗忘密码无法恢复。可用以下参数指定数据目录。

~~~powershell
java "-Dremote.home=D:\RemoteData" -jar .\build\SimpleRemote-JDK8.jar
~~~

## 使用

- 主页左侧是主机树，右侧是配置。右键编辑或删除，修改后点保存或取消。双击打开会话，切换到终端或文件标签后主机树隐藏。F11 切换全屏。
- 在「设置 → SSH 跳板机」新增，右键可设为默认、编辑或删除。未添加时连接下拉框只有直连和跟随全局默认。选了跟随默认却未配置默认项时会阻止连接。
- SSH 和 Telnet 的终端字体可选新宋体（默认）、Consolas、Cascadia Mono、Courier New 和 Lucida Console。打开表单时不扫描系统字体。已有配置保留原字体，直到手动更改。
- SSH 可分别设置默认本地目录和默认远程目录，留空使用桌面和远程家目录。本地常用目录在设置里全局维护，常用远程目录随主机保存。
- SSH 首次连接前请向管理员核对主机密钥指纹。指纹变化会阻止登录。核实服务器更换密钥后，可在设置中查看并忘记旧指纹。跳板机与目标各自校验，跳板机不可用时会报错。
- SSH 密码留空时连接前询问，私钥使用本地文件路径。Telnet 是明文协议，只在受信网络中使用。RDP 由系统提示凭据。
- 选中 SSH 连接后点文件管理，或在标签右键打开。左侧是本地，右侧是服务器。用竖线分隔多个常用目录。上传或下载遇到同名目标时会询问，目录合并可能覆盖同名子文件。删除不可撤销。
- 远程“编辑”使用系统编辑动作，“自定义编辑”选择可执行文件。保持文件标签打开，保存后等待日志出现“已回传”。并发编辑只比较远端大小和秒级修改时间，不能可靠识别所有冲突。临时副本保留在日志给出的位置。敏感文件需要自行保管。
- 关闭标签停止对应会话。开启系统托盘后关闭主窗口会隐藏程序，请从托盘退出。系统远程桌面窗口独立运行。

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

## 依赖

JSch（mwiede 版，BSD）、Bouncy Castle（MIT 类许可）、Apache Commons Net 与 Commons IO（Apache-2.0）、xterm.js（MIT，WebJar）、JNA 与 JNA Platform（Apache-2.0 或 LGPL-2.1+）。各依赖以独立 JAR 保留。终端使用本地资源，无需访问在线页面。
