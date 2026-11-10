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

                _putty.Dispose();
                _putty = null;
                DisposeProxy();
                if (_privateKey != null) File.Delete(_privateKey);
                GC.Collect();
                GC.SuppressFinalize(this);
            });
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
        private string MapHostKey(string key)
        {
            TcpKeepAliveProxy proxy = _proxy;
            if (proxy == null || string.IsNullOrEmpty(key)) return key;

            string local = "127.0.0.1:" + proxy.LocalPort;
            if (key.IndexOf(local, StringComparison.Ordinal) >= 0)
            {
                return key.Replace(local, _targetHost + ":" + _targetPort);
            }
            if (key.IndexOf("127.0.0.1", StringComparison.Ordinal) >= 0)
            {
                return key.Replace("127.0.0.1", _targetHost);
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
        /// 读取主机key
        /// </summary>
        private int VerifyHostKey_Event(string key, IntPtr otherstr, ref int readlen)
        {
            byte[] value = DatabaseServices.GetSshHostKey(MapHostKey(key));
            if (value == null) return 2;
            if (readlen < value.Length) return 1;

            readlen = value.Length;
            Marshal.Copy(value, 0, otherstr, readlen);
            return 0;
        }

        /// <summary>
        /// 写入主机key
        /// </summary>
        private void StoreHostKey_Event(string key, IntPtr otherstr, int readlen)
        {
            byte[] value = new byte[readlen];
            Marshal.Copy(otherstr, value, 0, readlen);
            DatabaseServices.SetSshHostKey(MapHostKey(key), value);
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