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

                NetworkStream localStream = local.GetStream();
                NetworkStream remoteStream = remote.GetStream();

                //上行：PuTTY -> 服务器
                Thread up = new Thread(() => Pump(localStream, remoteStream));
                up.IsBackground = true;
                up.Start();

                //下行：服务器 -> PuTTY（在当前线程里跑）
                Pump(remoteStream, localStream);
            }
            catch
            {
                //任何异常都只影响这一条会话，吞掉即可
            }
            finally
            {
                try { local.Close(); } catch { }
                try { if (remote != null) remote.Close(); } catch { }
            }
        }

        /// <summary>单向搬运字节；一方结束就整体关闭（简化半关闭处理）</summary>
        private static void Pump(NetworkStream from, NetworkStream to)
        {
            byte[] buffer = new byte[8192];
            try
            {
                while (true)
                {
                    int read = from.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    to.Write(buffer, 0, read);
                }
            }
            catch { }

            try { from.Close(); } catch { }
            try { to.Close(); } catch { }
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
            _stopped = true;
            try { _listener.Stop(); } catch { }
        }
    }
}
