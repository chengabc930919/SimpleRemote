using SimpleRemote.Modes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace SimpleRemote.Controls
{
    public class RemoteTabItem : TabItem
    {
        public delegate void EventClosed(object sender);

        public EventClosed Closed { get; set; }

        /// <summary>
        /// 这个标签对应的服务器。右键「打开文件管理」要靠它重新建一个连接，
        /// 所以必须由 RemoteTabControl.Open 在创建标签后回填。
        /// </summary>
        public DbItemRemoteLink LinkSettings { get; set; }

        /// <summary>该服务器的设置对象（文件页初始化需要）</summary>
        public DbItemSetting ItemSetting { get; set; }

        /// <summary>本标签是不是"文件上传下载"页面（是的话右键就不用再开一个了）</summary>
        public bool IsFileTransfer { get; set; }
    }
}
