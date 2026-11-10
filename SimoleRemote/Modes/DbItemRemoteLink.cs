using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SimpleRemote.Modes
{
    public class DbItemRemoteLink
    {
        public string Id { get; set; }
        public string ParentId { get; set; }
        public int Type { get; set; }
        public string Name { get; set; }
        public string Server { get; set; }
        public string UserName { get; set; }
        public string Password { get; set; }
        public string PrivateKey { get; set; }
        public string Description { get; set; }
        public bool IsExpander1 { get; set; }
        public bool IsExpander2 { get; set; }
        public double ExternalWindowWidth { get; set; }
        public double ExternalWindowHeight{ get; set; }
        public bool ExternalIsMaximize { get; set; }

        /// <summary>
        /// 文件上传下载的本地默认目录。为空表示使用桌面。
        /// </summary>
        public string FileTransferLocalDir { get; set; }

        /// <summary>
        /// 文件上传下载的远程默认目录。为空表示使用登录用户的家目录。
        /// </summary>
        public string FileTransferRemoteDir { get; set; }

        /// <summary>
        /// 常用远程目录列表（文件页远程路径下拉框的候选）。为空时默认只有家目录一项。
        /// 注意：常用**本地**目录是全局配置（见 DbItemSettingLocal），不放在连接上。
        /// </summary>
        public List<string> RemoteDirs { get; set; }

        /// <summary>
        /// 是否通过代理服务器（SSH 跳板机）连接。默认 false。
        /// </summary>
        public bool UseProxy { get; set; }

        /// <summary>
        /// 指定的代理服务器 Id。留空表示"跟随全局默认代理"。
        /// 注意这里是"跟随"，不是把当时的默认服务器 Id 记下来——
        /// 以后改了全局默认，这里会跟着变。
        /// </summary>
        public string ProxyId { get; set; }
    }
}
