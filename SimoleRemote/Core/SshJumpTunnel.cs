using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SimpleRemote.Core
{
    /// <summary>
    /// SSH 跳板机隧道：先 SSH 登录跳板机，再用本地端口转发（等价 `ssh -L`）
    /// 把 <c>目标主机:目标端口</c> 映射到 <c>127.0.0.1:LocalPort</c>。
    ///
    /// 上层（终端 / 文件传输）只需要连 <c>127.0.0.1:LocalPort</c>，
    /// 完全感知不到中间多了一跳。
    ///
    /// 【保活说明 —— 重要】
    /// 走跳板机时，长连接被拆成两段：
    /// <list type="number">
    /// <item>本机 → 跳板机：这条是我们自己持有的 SSH 连接，用 <c>SshClient.KeepAliveInterval</c>
    /// 发 SSH 层 keepalive 报文，**探活依然有效**；</item>
    /// <item>跳板机 → 目标服务器：这条 TCP 由跳板机自己发起，我们拿不到它的 socket，
    /// **无法设置 TCP 保活**，只能靠跳板机侧 sshd 的 ClientAliveInterval，或者依赖隧道里本身有数据流动。</item>
    /// </list>
    /// 第 2 点必须在文档和 UI 里写清楚，不能让人误以为"套了跳板机就万事大吉"。
    /// </summary>
    internal sealed class SshJumpTunnel : IDisposable
    {
        private SshClient _client;
        private ForwardedPortLocal _forwardedPort;
        private MemoryStream _keyStream;

        /// <summary>本机上可供上层连接的端口（回环地址）</summary>
        public int LocalPort { get; private set; }

        /// <summary>第一段（本机→跳板机）的 SSH 层保活是否已开启</summary>
        public bool KeepAliveEnabled { get; private set; }

        private readonly string _host;
        private readonly int _port;
        private readonly string _user;
        private readonly string _password;
        private readonly string _privateKey;
        private readonly string _targetHost;
        private readonly int _targetPort;
        private readonly int _keepAliveSeconds;

        public SshJumpTunnel(string host, int port, string user, string password, string privateKey,
                             string targetHost, int targetPort, int keepAliveSeconds)
        {
            _host = host;
            _port = port <= 0 ? 22 : port;
            _user = string.IsNullOrEmpty(user) ? "root" : user;
            _password = password ?? string.Empty;
            _privateKey = privateKey;
            _targetHost = targetHost;
            _targetPort = targetPort;
            _keepAliveSeconds = keepAliveSeconds <= 0 ? 15 : keepAliveSeconds;
        }

        public void Start()
        {
            List<AuthenticationMethod> methods = new List<AuthenticationMethod>();
            if (!string.IsNullOrWhiteSpace(_privateKey))
            {
                //私钥流需要在连接存续期间保持可用
                _keyStream = new MemoryStream(Encoding.UTF8.GetBytes(_privateKey));
                methods.Add(new PrivateKeyAuthenticationMethod(_user, new PrivateKeyFile(_keyStream)));
            }
            else
            {
                methods.Add(new PasswordAuthenticationMethod(_user, _password));
            }

            ConnectionInfo connectionInfo = new ConnectionInfo(_host, _port, _user, methods.ToArray());
            connectionInfo.Timeout = TimeSpan.FromSeconds(20);

            _client = new SshClient(connectionInfo);
            //第一段（本机→跳板机）的保活：SSH 层 keepalive@openssh.com
            try
            {
                _client.KeepAliveInterval = TimeSpan.FromSeconds(_keepAliveSeconds);
                KeepAliveEnabled = true;
            }
            catch { KeepAliveEnabled = false; }

            _client.Connect();

            int localPort = FindFreeLoopbackPort();
            _forwardedPort = new ForwardedPortLocal("127.0.0.1", (uint)localPort, _targetHost, (uint)_targetPort);
            _client.AddForwardedPort(_forwardedPort);
            _forwardedPort.Start();

            //以实际绑定成功的端口为准（理论上等于 localPort）
            LocalPort = (int)_forwardedPort.BoundPort;
            if (LocalPort <= 0) throw new Exception("跳板机端口转发启动失败。");
        }

        /// <summary>取一个当前空闲的回环端口（自己挑，避免依赖库对 0 端口的处理差异）</summary>
        private static int FindFreeLoopbackPort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        public void Dispose()
        {
            try
            {
                if (_forwardedPort != null)
                {
                    if (_forwardedPort.IsStarted) _forwardedPort.Stop();
                    _forwardedPort.Dispose();
                }
            }
            catch { }
            _forwardedPort = null;

            try
            {
                if (_client != null)
                {
                    if (_client.IsConnected) _client.Disconnect();
                    _client.Dispose();
                }
            }
            catch { }
            _client = null;

            try { if (_keyStream != null) _keyStream.Dispose(); }
            catch { }
            _keyStream = null;
        }
    }
}
