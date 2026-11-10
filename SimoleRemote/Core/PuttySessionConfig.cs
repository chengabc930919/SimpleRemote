using Microsoft.Win32;

namespace SimpleRemote.Core
{
    /// <summary>
    /// 为内嵌的 PuTTY 维护一个应用专属会话，用来注入“保活”配置。
    ///
    /// 背景：内嵌 putty.dll 导出的 Putty_Create 只接受 8 个参数（命令行为主），
    /// 其 Settings 结构体里没有任何 keepalive 字段，因此本项目从来不会开启 SSH 保活。
    /// PuTTY 的编译期默认是 PingInterval=0（关闭），于是在经过 NAT / 防火墙 /
    /// 云负载均衡的链路上，空闲一段时间后中间设备会静默丢弃连接状态，
    /// PuTTY 侧最终收到 Winsock 错误 10053（WSAECONNABORTED），
    /// 表现为 “Network error: Software caused connection abort”。
    ///
    /// 该 DLL 的命令行支持 -load，且配置层保留了 PingInterval / PingIntervalSecs /
    /// TCPKeepalives / Protocol 这几个键（字体与配色键名已被作者移除，只走 Settings
    /// 结构体），所以这里写入一个专属会话，再让连接命令行 -load 它。
    /// </summary>
    internal static class PuttySessionConfig
    {
        /// <summary>应用专属的 PuTTY 会话名（会被 -load 引用）</summary>
        public const string SessionName = "SimpleRemote";

        /// <summary>
        /// SSH 保活间隔（秒）。必须明显小于链路上最窄的空闲超时
        /// （F5 BIG-IP 默认 300 秒）。取 15 秒是为了即使中间设备配了更短的超时也留余量。
        /// </summary>
        public const int KeepAliveSeconds = 15;

        private const string SessionRegistryPath =
            @"Software\SimonTatham\PuTTY\Sessions\" + SessionName;

        /// <summary>
        /// 创建/更新应用专属会话并返回会话名；失败返回 null。
        /// 任何异常都被吞掉：保活只是增强，不能因此导致连接失败。
        /// </summary>
        public static string EnsureSession(string protocol)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SessionRegistryPath))
                {
                    if (key == null) return null;

                    // 协议必须与命令行一致：即使承载方先处理 -load，也不会把协议改错
                    key.SetValue("Protocol", protocol, RegistryValueKind.String);

                    // SSH 层保活（周期性发送 SSH 全局请求/忽略消息），新老键名都写
                    key.SetValue("PingInterval", KeepAliveSeconds, RegistryValueKind.DWord);
                    key.SetValue("PingIntervalSecs", KeepAliveSeconds, RegistryValueKind.DWord);

                    // TCP 层 SO_KEEPALIVE 开关（Windows 默认空闲 2 小时才探测，故只是补充）
                    key.SetValue("TCPKeepalives", 1, RegistryValueKind.DWord);
                }
                return SessionName;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 生成放在命令行最前面的 -load 参数；会话不可用时返回空串（退化为原有行为）。
        /// </summary>
        public static string BuildLoadArgument(string protocol)
        {
            string session = EnsureSession(protocol);
            return session == null ? string.Empty : $"-load \"{session}\"";
        }
    }
}
