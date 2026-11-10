using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace SimpleRemote.Core
{
    /// <summary>
    /// 本地 TCP 转发器。
    ///
    /// 用途：PuTTY 连到 127.0.0.1 上的临时端口，这里再连真实服务器，
    /// 并对"本机 → 服务器"这条出站 socket 显式开启 TCP 保活。
    ///
    /// 为什么必须这样做（实测结论）：
    ///   内嵌的定制 PuTTY DLL 既不发送 SSH 保活（会话里的 PingInterval 无效），
    ///   也没有对 socket 打开 SO_KEEPALIVE（TCPKeepalives 无效）。
    ///   于是经 F5 / NAT / 防火墙时，连接空闲几分钟就被中间设备回收，
    ///   PuTTY 报 "Network error: Software caused connection abort"（10053）。
    ///   而程序无法拿到 PuTTY 的 socket 句柄，所以只能改成自己持有出站连接。
    ///
    /// 保活使用 SIO_KEEPALIVE_VALS 逐 socket 设置，
    /// 不依赖系统注册表 KeepAliveTime，也不需要管理员权限。
    /// </summary>
    internal sealed class TcpKeepAliveProxy : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct tcp_keepalive
        {
            public uint onoff;
            public uint keepalivetime;
            public uint keepaliveinterval;
        }

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int WSAIoctl(
            IntPtr socket,
            int ioControlCode,
            ref tcp_keepalive inBuffer,
            int inBufferSize,
            IntPtr outBuffer,
            int outBufferSize,
            out int bytesReturned,
            IntPtr overlapped,
            IntPtr completionRoutine);

        /// <summary>SIO_KEEPALIVE_VALS = 0x98000004</summary>
        private const int SIO_KEEPALIVE_VALS = unchecked((int)0x98000004);

        /// <summary>探测重试间隔（毫秒）</summary>
        private const int ProbeIntervalMs = 3000;

        private readonly TcpListener _listener;
        private readonly string _targetHost;
        private readonly int _targetPort;
        private readonly int _keepAliveSeconds;
        private volatile bool _stopped;

        /// <summary>PuTTY 需要连接的本地端口</summary>
        public int LocalPort { get; private set; }

        /// <summary>保活是否成功设置到了出站 socket 上（仅供诊断）</summary>
        public bool KeepAliveApplied { get; private set; }

        public TcpKeepAliveProxy(string targetHost, int targetPort, int keepAliveSeconds)
        {
            if (string.IsNullOrEmpty(targetHost)) throw new ArgumentException("目标地址不能为空。");
            if (targetPort <= 0) targetPort = 22;
            if (keepAliveSeconds <= 0) keepAliveSeconds = 15;

            _targetHost = targetHost;
            _targetPort = targetPort;
            _keepAliveSeconds = keepAliveSeconds;

            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            LocalPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public void Start()
        {
            Thread thread = new Thread(AcceptLoop);
            thread.IsBackground = true;
            thread.Start();
        }

        private void AcceptLoop()
        {
            while (!_stopped)
            {
                TcpClient local;
                try
                {
                    local = _listener.AcceptTcpClient();
                }
                catch
                {
                    return;//监听已停止
                }

                Thread thread = new Thread(() => Handle(local));
                thread.IsBackground = true;
                thread.Start();
            }
        }

        private void Handle(TcpClient local)
        {
            TcpClient remote = null;
            try
            {
                remote = new TcpClient();
                remote.NoDelay = true;
                remote.Connect(_targetHost, _targetPort);
                EnableKeepAlive(remote.Client);

                LogProxy(string.Format("连接建立  本机端口={0} → {1}:{2}（TCP 保活 {3} 秒）",
                    LocalPort, _targetHost, _targetPort, _keepAliveSeconds));

                NetworkStream localStream = local.GetStream();
                NetworkStream remoteStream = remote.GetStream();

                //上行：PuTTY -> 服务器
                Thread up = new Thread(() => Pump(localStream, remoteStream, "上行(客户端->服务器)"));
                up.IsBackground = true;
                up.Start();

                //下行：服务器 -> PuTTY（在当前线程里跑）
                Pump(remoteStream, localStream, "下行(服务器->客户端)");
            }
            catch (Exception e)
            {
                LogProxy(string.Format("连接失败  本机端口={0} → {1}:{2}  原因={3}",
                    LocalPort, _targetHost, _targetPort, Describe(e)));
            }
            finally
            {
                try { local.Close(); } catch { }
                try { if (remote != null) remote.Close(); } catch { }
            }
        }

        /// <summary>
        /// 单向搬运字节；一方结束就整体关闭（简化半关闭处理）。
        ///
        /// 顺带记录**断开原因**和**该方向断开前的空闲秒数**：
        /// 这两个信息能直接指认"服务端正常结束"还是"中间设备强拆"，以及是否按空闲时间判决。
        /// </summary>
        private void Pump(NetworkStream from, NetworkStream to, string direction)
        {
            byte[] buffer = new byte[8192];
            long lastActivity = Environment.TickCount;
            string reason;

            try
            {
                while (true)
                {
                    int read = from.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        reason = "对端正常关闭（读到 0 字节 / FIN）";
                        break;
                    }

                    lastActivity = Environment.TickCount;
                    to.Write(buffer, 0, read);
                }
            }
            catch (Exception e)
            {
                reason = "异常中断：" + Describe(e);
            }

            long idleSeconds = (Environment.TickCount - lastActivity) / 1000;
            LogProxy(string.Format("连接断开  本机端口={0}  方向={1}  原因={2}  断开前该方向空闲 {3} 秒",
                LocalPort, direction, reason ?? "未知", idleSeconds));

            try { from.Close(); } catch { }
            try { to.Close(); } catch { }
        }

        /// <summary>把异常翻译成能看出"是 FIN 还是 RST"的文字</summary>
        private static string Describe(Exception e)
        {
            if (e == null) return "未知";

            SocketException socketError = e as SocketException;
            if (socketError == null && e.InnerException != null) socketError = e.InnerException as SocketException;

            if (socketError != null)
            {
                switch (socketError.SocketErrorCode)
                {
                    case SocketError.ConnectionReset:
                        return "ConnectionReset（RST 强拆）";
                    case SocketError.ConnectionAborted:
                        return "ConnectionAborted（本机协议栈中止）";
                    case SocketError.TimedOut:
                        return "TimedOut（重传超时，链路可能已断）";
                    case SocketError.NetworkUnreachable:
                    case SocketError.HostUnreachable:
                        return "网络/主机不可达";
                    default:
                        return socketError.SocketErrorCode + "（" + socketError.Message + "）";
                }
            }

            return e.GetType().Name + "：" + e.Message;
        }

        private static long _logSequence;

        /// <summary>
        /// 转发器诊断日志：回答"谁先关""断开前空闲多久""保活有没有配上"。
        /// 每行带毫秒时间戳和全局递增序号，便于判断两条"断开"记录的先后。
        /// 路径 %TEMP%\SimpleRemote\proxy.log，超过 300KB 自动重置；不含任何口令。
        /// </summary>
        internal static void LogProxy(string text)
        {
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SimpleRemote");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

                string file = System.IO.Path.Combine(dir, "proxy.log");
                System.IO.FileInfo info = new System.IO.FileInfo(file);
                if (info.Exists && info.Length > 300 * 1024) System.IO.File.Delete(file);

                long sequence = System.Threading.Interlocked.Increment(ref _logSequence);
                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff}  #{1,-4} {2}",
                    DateTime.Now, sequence, text);

                System.IO.File.AppendAllText(file, line + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>对出站 socket 开启 TCP 保活（逐 socket，不依赖注册表）</summary>
        private void EnableKeepAlive(Socket socket)
        {
            //先打开 SO_KEEPALIVE
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            }
            catch { }

            //再用 SIO_KEEPALIVE_VALS 指定具体间隔
            try
            {
                tcp_keepalive keepAlive = new tcp_keepalive();
                keepAlive.onoff = 1;
                keepAlive.keepalivetime = (uint)(_keepAliveSeconds * 1000);
                keepAlive.keepaliveinterval = ProbeIntervalMs;

                int returned;
                int result = WSAIoctl(socket.Handle, SIO_KEEPALIVE_VALS,
                    ref keepAlive, Marshal.SizeOf(typeof(tcp_keepalive)),
                    IntPtr.Zero, 0, out returned, IntPtr.Zero, IntPtr.Zero);
                KeepAliveApplied = result == 0;
            }
            catch
            {
                KeepAliveApplied = false;
            }
        }

        public void Dispose()
        {
                        LogProxy("转发器释放（页面关闭或主动清理，会连带关闭其下所有连接）");
_stopped = true;
            try { _listener.Stop(); } catch { }
        }
    }
}
