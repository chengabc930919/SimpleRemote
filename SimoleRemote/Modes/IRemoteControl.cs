using System;

namespace SimpleRemote.Modes
{
    public interface IRemoteControl
    {
        void Remove();
        void Jump();

        /// <summary>按用途打开页面（终端 / 文件上传下载）</summary>
        void Open(DbItemRemoteLink linkSettings, DbItemSetting itemSetting, bool jump, RemoteOpenKind kind);

        event EventHandler OnRemove;
        bool FullScreen(bool state);
    }
}
