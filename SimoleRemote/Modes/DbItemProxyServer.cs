namespace SimpleRemote.Modes
{
    /// <summary>
    /// 全局 SSH 跳板机（也就是"代理服务器"）配置。
    ///
    /// 工作方式：连接目标服务器时，先 SSH 登录这台跳板机，再用**本地端口转发**
    /// （等价于 `ssh -L`）把 `目标主机:目标端口` 映射到本机回环地址上的一个临时端口，
    /// 之后终端与文件传输的流量都经过这条隧道中转。
    ///
    /// 这样设计的两个好处：
    /// 1) 终端（PuTTY）与文件传输（SftpClient）共用同一条隧道，只需一次登录跳板机；
    /// 2) 上层完全不用改，因为它们本来就是连"本机回环端口"。
    /// </summary>
    public class DbItemProxyServer
    {
        public string Id { get; set; }

        /// <summary>显示用名称</summary>
        public string Name { get; set; }

        /// <summary>跳板机地址</summary>
        public string Host { get; set; }

        /// <summary>跳板机 SSH 端口</summary>
        public int Port { get; set; }

        public string UserName { get; set; }

        public string Password { get; set; }

        /// <summary>是否为默认跳板机（全局最多一个）</summary>
        public bool IsDefault { get; set; }

        /// <summary>列表/下拉框里显示的文字</summary>
        public string DisplayText
        {
            get
            {
                string endpoint = (Host ?? string.Empty) + ":" + Port;
                if (string.IsNullOrEmpty(Name)) return endpoint;
                return Name + "  (" + endpoint + ")";
            }
        }

        /// <summary>列表"地址"列</summary>
        public string EndPoint
        {
            get { return (Host ?? string.Empty) + ":" + Port; }
        }

        /// <summary>列表"默认"列</summary>
        public string DefaultText
        {
            get { return IsDefault ? "默认" : string.Empty; }
        }

        public DbItemProxyServer Clone()
        {
            return new DbItemProxyServer
            {
                Id = Id,
                Name = Name,
                Host = Host,
                Port = Port,
                UserName = UserName,
                Password = Password,
                IsDefault = IsDefault
            };
        }
    }
}
