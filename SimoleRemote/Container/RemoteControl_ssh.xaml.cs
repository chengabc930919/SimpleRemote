using SimpleRemote.Core;
using SimpleRemote.Modes;
using SimpleRemote.Native;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SimpleRemote.Container
{
    /// <summary>
    /// RemoteControl_SSH.xaml 的交互逻辑
    /// </summary>
    public partial class RemoteControl_ssh : BaseRemoteControl
    {
        private const int ERROR_NOTIC = 0;
        private const int ERROR_FATAL = 1;

        private Putty _putty;
        private string _privateKey;

        /// <summary>本地 TCP 转发器（由它持有出站 socket，才能真正开 TCP 保活）</summary>
        private TcpKeepAliveProxy _proxy;
        /// <summary>SSH 跳板机隧道（未勾选代理时为 null）</summary>
        private SshJumpTunnel _tunnel;
        /// <summary>终端右键菜单（复制 / 粘贴 / 常用命令）</summary>
        private string _targetHost;
        private int _targetPort;

        private Putty.ErrorEvent _event_error;
        private Putty.SecurityAlertEvent _event_securityAlert;
        private Putty.ConnectedEvent _event_connected;
        private Putty.VerifyHostKeyEvent _event_verifyhostkey;
        private Putty.StoreHostKeyEvent _event_storehostkey;
        private Putty.KeyDownEvent _event_keydown;
        private Putty.MouseMoveEvent _event_mousemove;
        private Putty.DebugEvent _event_debug;

        /// <summary>尺寸变化停止后补一次贴合，避免拖动过程中的中间尺寸被固化</summary>
        private DispatcherTimer _resizeTimer;

        public RemoteControl_ssh(ContentControl contentControl)
            : base(contentControl)
        {
            InitializeComponent();

            _resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _resizeTimer.Tick += (sender, e) =>
            {
                _resizeTimer.Stop();
                SyncTerminalSize();
            };

            try
            {
                _putty = new Putty();
                _event_error = Error_Event;
                _event_securityAlert = SecurityAlert_Event;
                _event_connected = Connected_Event;
                _event_verifyhostkey = VerifyHostKey_Event;
                _event_storehostkey = StoreHostKey_Event;
                _event_keydown = KeyDown_Event;
                _event_mousemove = MouseMove_Event;
                _event_debug = Debug_Event;

                _putty.SetCallback(_event_error, _event_connected, _event_securityAlert, _event_verifyhostkey,
                                   _event_storehostkey, _event_keydown, _event_mousemove, _event_debug);
                if (!_putty.Init())
                {
                    string errorText = Marshal.PtrToStringAnsi(_putty.GetError());
                    throw new Exception(errorText);
                }
            }
            catch (Exception e)
            {
                throw new Exception($"加载putty失败,{e.Message}。");
            }
        }

        private void Debug_Event(IntPtr text)
        {
            Debug.WriteLine(Marshal.PtrToStringAnsi(text));
        }

        public override void Connect(DbItemRemoteLink linkSettings, DbItemSetting lastSetting)
        {
            DbItemSettingSsh lastSettingSsh = lastSetting as DbItemSettingSsh;
            if (lastSettingSsh == null) return;

            string[] values = linkSettings.Server.Split(':');
            if (values.Length > 2) throw new Exception($"服务器地址不正确。");//地址不正确
            string server = values[0];

            int targetPort = 22;
            if (values.Length == 2 && !int.TryParse(values[1], out targetPort)) targetPort = 22;
            if (targetPort <= 0) targetPort = 22;

            //实测结论：定制 PuTTY DLL 既不发送 SSH 保活（会话里的 PingInterval 无效），
            //也没有给 socket 打开 SO_KEEPALIVE（TCPKeepalives 无效）。因此经 F5 / NAT 时，
            //连接空闲几分钟就会被中间设备静默回收，表现为
            //"Network error: Software caused connection abort"。
            //由于拿不到 PuTTY 的 socket 句柄，这里改成由程序自己转发，
            //这样才能对出站 socket 用 SIO_KEEPALIVE_VALS 设置保活。
            string puttyHost = server;
            string puttyPort = $"-P {targetPort}";
            _proxy = null;
            _targetHost = server;
            _targetPort = targetPort;

            //如果该连接勾选了代理服务器：先建 SSH 跳板机隧道，
            //转发器的出站目标改成隧道在本机的端口，PuTTY 依然只连本机回环。
            string upstreamHost = server;
            int upstreamPort = targetPort;
            DbItemProxyServer proxyServer = ProxyServices.ResolveProxy(linkSettings);
            if (proxyServer != null)
            {
                try
                {
                    _tunnel = new SshJumpTunnel(proxyServer.Host, proxyServer.Port,
                        proxyServer.UserName, proxyServer.Password, null,
                        server, targetPort, PuttySessionConfig.KeepAliveSeconds);
                    _tunnel.Start();
                    upstreamHost = "127.0.0.1";
                    upstreamPort = _tunnel.LocalPort;
                }
                catch (Exception proxyException)
                {
                    //跳板机连不上就报错退出，不能悄悄直连（用户以为走了跳板结果没走）
                    _tunnel?.Dispose();
                    _tunnel = null;
                    throw new Exception("通过代理服务器（跳板机）" + proxyServer.DisplayText +
                                        "建立隧道失败：" + proxyException.Message);
                }
            }

            try
            {
                _proxy = new TcpKeepAliveProxy(upstreamHost, upstreamPort, PuttySessionConfig.KeepAliveSeconds);
                _proxy.Start();
                puttyHost = "127.0.0.1";
                puttyPort = $"-P {_proxy.LocalPort}";
            }
            catch
            {
                //转发器起不来就退回直连，绝不能让连接本身失败
                _proxy = null;
            }

            //载入应用专属会话（保活配置对 PuTTY 无效，保留仅为兼容/无害）
            string load = PuttySessionConfig.BuildLoadArgument("ssh");

            IntPtr parentHwnd = FormsControl.Handle;
            //Putty 窗口按像素贴合宿主控件；控件尚未完成布局(例如外层还是 Collapsed)时
            //才退回到窗口尺寸，随后在连接成功后会再由 SyncTerminalSize 校正一次。
            int width = FormsControl.ClientSize.Width;
            int height = FormsControl.ClientSize.Height;
            if (width <= 0 || height <= 0)
            {
                Window windows = Window.GetWindow(this);
                width = (int)windows.Width - 4;
                height = (int)windows.Height - 34;
            }
            Thread thread = new Thread(() =>
            {
                Putty.Settings settings = new Putty.Settings
                {
                    fontname = lastSettingSsh.FontName,
                    fontsize = lastSettingSsh.FontSize,
                    curtype = lastSettingSsh.Cursor - 1,
                    linecodepage = Encoding.GetEncoding(lastSettingSsh.Character).BodyName,
                    backspaceisdelete = lastSettingSsh.Fallbackkeys - 1,
                    mouseisxterm = lastSettingSsh.MouseAction - 1,
                    puttycolor = new Putty.PuttyColor(lastSettingSsh.GetPuttyColor()),
                    rxvthomeend = lastSettingSsh.HomeAndEnd - 1,
                    functionkeys = lastSettingSsh.FnAndKeypad - 1,
                    cjkambigwide = lastSettingSsh.CJKAmbigWide.Value,
                    capslockcyr = lastSettingSsh.CapsLockCyr.Value,
                    crimplieslf = lastSettingSsh.CRImpliesLF.Value,
                    lfimpliescr = lastSettingSsh.LFImpliesCR.Value,
                };

                string user = string.IsNullOrEmpty(linkSettings.UserName) ? "" : $"-l {linkSettings.UserName}";
                string pw = null;
                if (string.IsNullOrWhiteSpace(linkSettings.PrivateKey))
                {
                    pw = string.IsNullOrEmpty(linkSettings.Password) ? "" : $"-pw {linkSettings.Password}";
                }
                else
                {
                    _privateKey = Path.GetTempPath() + linkSettings.Id;
                    using (StreamWriter streamWriter = new StreamWriter(_privateKey, false, Encoding.ASCII))
                    {
                        streamWriter.Write(linkSettings.PrivateKey);
                        streamWriter.Flush();
                    }
                    pw = $"-i \"{_privateKey}\"";
                }

                if (!_putty.Create(parentHwnd, $"{load} -ssh {puttyPort} {user} {pw} {puttyHost}", 0, 0, width, height, settings))
                {
                    string errorText = Marshal.PtrToStringAnsi(_putty.GetError());
                    Dispatcher.Invoke(() => { OnFatalError?.Invoke("错误", errorText); });
                }

                    //Create 返回说明 PuTTY 已经退出（用户关窗口 / 收到服务端断开 / 内部错误）
                    TcpKeepAliveProxy.LogProxy("PuTTY 已退出（终端会话结束），随后关闭转发器");
                    _putty.Dispose();
                    _putty = null;
                    DisposeProxy();                if (_privateKey != null) File.Delete(_privateKey);
                GC.Collect();
                GC.SuppressFinalize(this);
            });
            thread.IsBackground = true;
            thread.Start();
        }

        public override void Release()
        {
            //先把右键菜单从窗口过程上摘下来，再销毁 PuTTY 窗口
            try
            {
            }
            catch { }

            _putty?.Exit();
            DisposeProxy();
        }

        /// <summary>释放本地转发器（只影响转发，不影响已建立的 PuTTY 窗口）</summary>
        private void DisposeProxy()
        {
            TcpKeepAliveProxy proxy = _proxy;
            _proxy = null;
            if (proxy != null)
            {
                try { proxy.Dispose(); } catch { }
            }

            //跳板机隧道最后释放：转发器先停，隧道再断
            SshJumpTunnel tunnel = _tunnel;
            _tunnel = null;
            if (tunnel != null)
            {
                try { tunnel.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// 把 PuTTY 看到的 "127.0.0.1:本地端口" 还原成真实服务器，
        /// 使主机密钥仍然按服务器地址记录，行为与直连时一致。
        /// </summary>
        /// <summary>
        /// 把 PuTTY 传进来的、形如 ssh-ed25519@52798:127.0.0.1 的 key
        /// 归一成"真实服务器"的稳定形态 ssh-ed25519@22:10.0.0.5。
        ///
        /// 【为什么必须归一】这个 key 里带的是**本机转发器的临时端口**，每连一次就变一个：
        /// 不归一的话"存进去的 id"和"下次查的 id"永远不同 →
        /// 表现为每次连接都弹指纹确认框，而指纹每次都一模一样。
        ///
        /// 注意 key 的格式是 算法@端口:主机，**端口在冒号前面**，
        /// 所以不能用 "127.0.0.1:端口" 这种写法去替换。
        /// </summary>
        private string MapHostKey(string key)
        {
            TcpKeepAliveProxy proxy = _proxy;
            return NormalizeHostKey(key, proxy == null ? 0 : proxy.LocalPort, _targetHost, _targetPort);
        }

        /// <summary>
        /// 主机密钥 id 的归一化实现（静态，便于单测）。
        /// localProxyPort 传 0 表示当前没有用转发器（直连）。
        /// </summary>
        private static string NormalizeHostKey(string key, int localProxyPort, string targetHost, int targetPort)
        {
            if (string.IsNullOrEmpty(key)) return key;
            if (string.IsNullOrEmpty(targetHost)) return key;

            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
                key, @"^(?<algo>.*)@(?<port>\d+):(?<host>.+)$");
            if (!match.Success) return key;

            string algo = match.Groups["algo"].Value;
            int port;
            int.TryParse(match.Groups["port"].Value, out port);
            string host = match.Groups["host"].Value;

            bool isLoopback = host == "127.0.0.1" || host == "::1" || host == "localhost";
            bool isOurEphemeralPort = localProxyPort > 0 && port == localProxyPort;

            //只有"指向本机回环"（或正好是我们转发器的临时端口）的才还原成真实服务器；
            //直连时 host 本身就是真实服务器，保持原样。
            if (isLoopback || isOurEphemeralPort)
            {
                return algo + "@" + targetPort + ":" + targetHost;
            }

            return key;
        }
        /// <summary>
        /// 连接成功
        /// </summary>
        public void Connected_Event()
        {
            Dispatcher.Invoke(() =>
            {
                OnConnected.Invoke();
            });
            _putty.Show();
            //Show() 之后窗口才真正挂到宿主控件上，此时再贴合一次尺寸，
            //确保终端行列数与可见区域一致（避免最后一行落在可视区之外）。
            Dispatcher.BeginInvoke(new Action(SyncTerminalSize));

            //给终端装右键菜单（复制 / 添加到复制列表 / 粘贴 / 从复制列表粘贴 / 常用命令）
        }

        private void Error_Event(int level, IntPtr title, IntPtr text, int lParam)
        {
            Dispatcher.Invoke(() =>
            {
                if (level == ERROR_FATAL) OnFatalError?.Invoke(Marshal.PtrToStringAnsi(title), Marshal.PtrToStringAnsi(text));
                if (level == ERROR_NOTIC) OnNonfatal?.Invoke(Marshal.PtrToStringAnsi(title), Marshal.PtrToStringAnsi(text));
            });
        }

        /// <summary>
        /// 弹出安全提示
        /// </summary>
        private int SecurityAlert_Event(IntPtr text)
        {
            int ret = -1;
            MessageDialog.ButtnClick buttnClick = (type) =>
            {
                ret = type;
                if (ret == MessageDialog.IDCANCEL)
                {
                    Dispatcher.Invoke(() => { Closed?.Invoke(); });
                }
            };

            Dispatcher.Invoke(() =>
            {
                MessageDialog.Show(ParentControl, "安全警告", Marshal.PtrToStringAnsi(text), MessageDialog.MB_YESNOCANCEL,
                                   buttnClick, MessageDialog.IDCANCEL, 60);
            });

            while (true)
            {
                Thread.Sleep(15);
                if (ret >= 0) break;
            }

            return ret;
        }

        /// <summary>
        /// 读取主机key。
        ///
        /// 返回值约定：0=已把密钥拷进 otherstr；1=缓冲区不够；2=没有记录。
        /// 【关键】返回 1 时必须把所需长度写回 readlen。否则调用方不知道要多大缓冲区，
        /// 会拿同样大小反复调用，最终当成"没有记录"直接弹指纹确认框 —— 这正好对应
        /// "每次都问一遍、指纹还都一样"的现象。
        /// </summary>
        private int VerifyHostKey_Event(string key, IntPtr otherstr, ref int readlen)
        {
            byte[] value = FindStoredHostKey(key);
            if (value == null)
            {
                LogHostKey("查不到", key, null);
                return 2;
            }

            if (readlen < value.Length)
            {
                readlen = value.Length;   //告诉调用方需要多大
                LogHostKey("缓冲区不足", key, value);
                return 1;
            }

            readlen = value.Length;
            Marshal.Copy(value, 0, otherstr, readlen);
            LogHostKey("命中", key, value);
            return 0;
        }

        /// <summary>
        /// 写入主机key。
        ///
        /// 同一条连接可能被 PuTTY 写成 "host" 或 "host:port"，所以把**所有候选写法各存一份**，
        /// 下次无论用哪种写法查都能命中。
        /// </summary>
        private void StoreHostKey_Event(string key, IntPtr otherstr, int readlen)
        {
            if (readlen <= 0) return;

            byte[] value = new byte[readlen];
            Marshal.Copy(otherstr, value, 0, readlen);

            foreach (string candidate in HostKeyCandidates(key))
            {
                try { DatabaseServices.SetSshHostKey(candidate, value); }
                catch (Exception e) { Debug.WriteLine("保存主机密钥失败：" + e.Message); }
            }

            LogHostKey("已保存", key, value);
        }

        /// <summary>按候选写法依次查主机密钥，命中即返回</summary>
        private byte[] FindStoredHostKey(string key)
        {
            foreach (string candidate in HostKeyCandidates(key))
            {
                try
                {
                    byte[] value = DatabaseServices.GetSshHostKey(candidate);
                    if (value != null && value.Length > 0) return value;
                }
                catch (Exception e)
                {
                    Debug.WriteLine("读取主机密钥失败：" + e.Message);
                }
            }
            return null;
        }

        /// <summary>
        /// 一条连接的主机密钥候选 id：
        /// 1) 经 MapHostKey 还原成真实服务器后的写法；
        /// 2) 去掉端口后的纯主机名；
        /// 3) 补上 ":22" 的写法。
        /// 用来兼容 PuTTY 不同配置下 "host" / "host:port" 的差异。
        /// </summary>
        private System.Collections.Generic.IEnumerable<string> HostKeyCandidates(string rawKey)
        {
            if (string.IsNullOrEmpty(rawKey)) yield break;

            string normalized = MapHostKey(rawKey);
            yield return normalized;      //标准写法：算法@真实端口:真实主机

            //兼容：某些版本可能不带端口，只给"算法@主机"
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
                normalized, @"^(?<algo>.*)@(?<port>\d+):(?<host>.+)$");
            if (match.Success)
            {
                string algo = match.Groups["algo"].Value;
                string host = match.Groups["host"].Value;
                yield return algo + "@" + host;
            }
        }
        /// <summary>
        /// 主机密钥诊断日志。只记 key、长度、SHA256 前 16 位，**不记任何密码**。
        /// 路径 %TEMP%\SimpleRemote\hostkey.log，超过 200KB 自动重置。
        /// </summary>
        private static void LogHostKey(string action, string key, byte[] value)
        {
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SimpleRemote");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

                string file = System.IO.Path.Combine(dir, "hostkey.log");
                System.IO.FileInfo info = new System.IO.FileInfo(file);
                if (info.Exists && info.Length > 200 * 1024) System.IO.File.Delete(file);

                string digest = "-";
                if (value != null)
                {
                    using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] hash = sha.ComputeHash(value);
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                        digest = sb.ToString();
                    }
                }

                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss}  {1}\tkey=\"{2}\"\tlen={3}\tsha256={4}",
                    DateTime.Now, action, key, value == null ? 0 : value.Length, digest);

                System.IO.File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
        /// <summary>
        /// 键盘按下事件
        /// </summary>
        private void KeyDown_Event(int wParam, int lParam)
        {
        }

        /// <summary>
        /// 鼠标移动
        /// </summary>
        private void MouseMove_Event(int wParam, int lParam)
        {
            MouseMoveProc?.Invoke(wParam, lParam);
        }

        /// <summary>
        /// 让 PuTTY 终端窗口严格贴合宿主控件的像素尺寸，促使其重新计算行列数。
        /// </summary>
        private void SyncTerminalSize()
        {
            Putty putty = _putty;
            if (putty == null) return;

            int width = FormsControl.ClientSize.Width;
            int height = FormsControl.ClientSize.Height;
            if (width <= 0 || height <= 0) return;

            putty.Move.Invoke(0, 0, width, height);
        }

        private void FormsControl_SizeChanged(object sender, EventArgs e)
        {
            if (FormsControl.ClientSize.Width <= 0 || FormsControl.ClientSize.Height <= 0) return;
            SyncTerminalSize();
            //拖动窗口时布局会连续给出中间尺寸，停止拖动后再补一次，保证最终尺寸生效
            if (_resizeTimer != null)
            {
                _resizeTimer.Stop();
                _resizeTimer.Start();
            }
        }
    }
}