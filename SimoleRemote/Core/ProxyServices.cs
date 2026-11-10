using SimpleRemote.Modes;

namespace SimpleRemote.Core
{
    /// <summary>
    /// 代理服务器（SSH 跳板机）解析逻辑。
    /// </summary>
    public static class ProxyServices
    {
        /// <summary>
        /// 解析某个连接实际要使用的代理服务器；返回 null 表示直连。
        ///
        /// 注意"默认"的语义：连接配置里的 ProxyId 为空表示**跟随全局默认**，
        /// 这里是每次实时去数据库取当前默认的那台，而不是把当时的服务器记下来。
        /// 所以改了全局默认之后，所有"跟随默认"的连接都会跟着变。
        /// </summary>
        public static DbItemProxyServer ResolveProxy(DbItemRemoteLink link)
        {
            if (link == null || !link.UseProxy) return null;

            if (!string.IsNullOrEmpty(link.ProxyId))
            {
                DbItemProxyServer specified = DatabaseServices.GetProxyServer(link.ProxyId);
                if (specified != null) return specified;
                //指定的那台已经被删了：退回默认，不要因此连不上
            }

            return DatabaseServices.GetDefaultProxyServer();
        }
    }
}
