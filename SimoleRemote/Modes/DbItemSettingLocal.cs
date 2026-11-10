using System.Collections.Generic;

namespace SimpleRemote.Modes
{
    /// <summary>
    /// 全局本地设置（不跟服务器绑定）。
    ///
    /// 注意与 DbItemRemoteLink 的区别：
    ///   · 常用**远程**目录是跟着服务器走的 —— 不同服务器路径不一样，所以存在 DbItemRemoteLink 上；
    ///   · 常用**本地**目录是这台电脑自己的事，跟连哪台服务器无关，所以是全局一份。
    /// </summary>
    public class DbItemSettingLocal
    {
        /// <summary>固定为 "default"：全局只有一份</summary>
        public string Id { get; set; }

        /// <summary>常用本地目录（文件页本地路径下拉框的候选）</summary>
        public List<string> LocalDirs { get; set; }
    }
}
