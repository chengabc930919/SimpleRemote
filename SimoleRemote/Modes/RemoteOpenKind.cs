namespace SimpleRemote.Modes
{
    /// <summary>
    /// 远程页面的用途。同一个服务器既可以开终端，也可以开文件上传下载。
    /// </summary>
    public enum RemoteOpenKind
    {
        /// <summary>终端（RDP / SSH / Telnet）</summary>
        Terminal,

        /// <summary>文件上传下载（SFTP，仅 SSH 服务器）</summary>
        FileTransfer
    }
}
