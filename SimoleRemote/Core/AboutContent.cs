using System.Collections.Generic;

namespace SimpleRemote.Core
{
    /// <summary>关于页里的一行：Key 为空时是普通条目，IsHeader 为组内小标题</summary>
    public sealed class AboutLine
    {
        public string Key;
        public string Text;
        public bool IsHeader;

        public static AboutLine Item(string text)
        {
            return new AboutLine { Text = text };
        }

        public static AboutLine Pair(string key, string text)
        {
            return new AboutLine { Key = key, Text = text };
        }

        public static AboutLine Header(string text)
        {
            return new AboutLine { Text = text, IsHeader = true };
        }
    }

    /// <summary>关于页里的一个区块</summary>
    public sealed class AboutSection
    {
        public string Title;
        public string Hint;
        public List<AboutLine> Lines = new List<AboutLine>();
    }

    /// <summary>
    /// 关于页的内容：功能清单 + 常用 Linux / vi / 命令行快捷键。
    /// 全部是静态文案，放在这里而不是 XAML 里，原因有两个：
    /// 1) XAML 里几百行静态文本改起来很痛苦；
    /// 2) 这里可以按"分段 + 键值对"的结构写，渲染逻辑只有一份。
    /// </summary>
    public static class AboutContent
    {
        /// <summary>
        /// 关于页的内容顺序（按用户要求）：
        ///   1) 常用快捷键（vi/vim、Linux 命令行）
        ///   2) Linux 常用命令（按类别分小标题）
        ///   3) 本版本新增功能（放最后）
        /// </summary>
        public static List<AboutSection> Build()
        {
            List<AboutSection> sections = new List<AboutSection>();
            sections.Add(BuildVimShortcuts());
            sections.Add(BuildShellShortcuts());
            sections.Add(BuildLinuxCommands());
            sections.Add(BuildFeatures());
            return sections;
        }

        /// <summary>
        /// Linux 常用命令：内置命令库（TerminalCommandLibrary），
        /// 每个类别一个小标题，左边显示命令本体（等宽），右边是说明。
        /// </summary>
        private static AboutSection BuildLinuxCommands()
        {
            AboutSection section = new AboutSection
            {
                Title = "Linux 常用命令",
                Hint = "按类别分组；左边是命令原文，尖括号式的部分（如 文件路径）是占位符，用时换成真实值"
            };

            foreach (TerminalCommandCategory category in TerminalCommandLibrary.Build())
            {
                section.Lines.Add(AboutLine.Header(category.Name));

                if (!string.IsNullOrEmpty(category.Hint))
                {
                    section.Lines.Add(AboutLine.Item(category.Hint));
                }

                foreach (TerminalCommand command in category.Commands)
                {
                    //左边放命令原文（等宽好读），右边放这条命令是干什么的
                    section.Lines.Add(AboutLine.Pair(command.Text, command.Name));
                }
            }

            return section;
        }

        #region 功能清单

        private static AboutSection BuildFeatures()
        {
            AboutSection section = new AboutSection
            {
                Title = "本版本新增功能",
                Hint = "本版本在原版基础上新增/修复的内容"
            };

            section.Lines.Add(AboutLine.Header("连接管理"));
            section.Lines.Add(AboutLine.Item("批量多选删除：Ctrl+点击 逐项、Shift+点击 区间、Ctrl+A 全选、Esc 取消"));
            section.Lines.Add(AboutLine.Item("密码框眼睛按钮：点一下显示明文，可直接选中复制；再点回密文"));
            section.Lines.Add(AboutLine.Item("全局代理服务器（SSH 跳板机）：可配多台、可设默认；每个连接可勾选是否使用"));
            section.Lines.Add(AboutLine.Item("连接里的代理可选「跟随全局默认」：改了全局默认，所有跟随的连接自动跟着变"));
            section.Lines.Add(AboutLine.Item("每个连接可配多个「常用远程目录」，默认带家目录"));
            section.Lines.Add(AboutLine.Item("「常用本地目录」是全局配置（设置页里配），与连接哪台服务器无关"));

            section.Lines.Add(AboutLine.Header("已打开的标签"));
            section.Lines.Add(AboutLine.Item("标签右键：关闭其他、关闭全部、为当前服务器打开文件管理"));
            section.Lines.Add(AboutLine.Item("关闭标签或退出程序都会释放连接资源；「关闭全部」后自动回到主页"));

            section.Lines.Add(AboutLine.Header("终端（SSH / Telnet）"));
            section.Lines.Add(AboutLine.Item("空闲不再掉线：本地 TCP 转发 + 逐 socket 保活（15 秒），不再依赖 PuTTY 自身的保活"));
            section.Lines.Add(AboutLine.Item("修复：拖动缩小窗口后，最下面那行命令行显示不全"));
            section.Lines.Add(AboutLine.Item("终端内右键保持 PuTTY 原生行为（Ctrl+Insert 复制、Shift+Insert 粘贴、右键粘贴）"));

            section.Lines.Add(AboutLine.Header("文件传输（SFTP）"));
            section.Lines.Add(AboutLine.Item("FileZilla 式双栏：左侧本地、右侧远程；上下与左右都能拖动分隔"));
            section.Lines.Add(AboutLine.Item("上传 / 下载，支持整个目录（含空的子目录），目标端结构保持原名不变"));
            section.Lines.Add(AboutLine.Item("右键：刷新、新建目录、新建文件、重命名、删除（二次确认）、复制完整路径"));
            section.Lines.Add(AboutLine.Item("右键：编辑（默认程序）、自定义编辑（指定 exe）、修改文件权限与属主、添加到队列、上传、下载"));
            section.Lines.Add(AboutLine.Item("权限与所有者分两列显示：rwx 权限、用户/组（读不到名字时显示数字）"));
            section.Lines.Add(AboutLine.Item("目录、文本、脚本、代码、ZIP、JAR、其他文件使用不同图标；点列头排序仍保持目录在前"));
            section.Lines.Add(AboutLine.Item("传输队列：右键取消排队、清空记录；日志框右键清空日志"));
            section.Lines.Add(AboutLine.Item("传输/删除/重命名/新建之后自动刷新列表"));
            section.Lines.Add(AboutLine.Item("空闲不被动断开：与终端共用同一套保活转发，断线还会自动重连并记日志"));
            section.Lines.Add(AboutLine.Item("远程文件编辑：下载到本地临时目录→用默认或指定程序打开→每次保存自动上传回原路径"));
            section.Lines.Add(AboutLine.Item("快捷键：F2 重命名（单个）、Delete 删除（单个或多个）、F5 刷新"));
            section.Lines.Add(AboutLine.Item("Ctrl+点击、Shift+点击 多选；多选后可上传、下载、编辑、删除、复制路径、批量改权限"));

            section.Lines.Add(AboutLine.Header("其它"));
            section.Lines.Add(AboutLine.Item("关于页改为「常用快捷键 → Linux 常用命令 → 新增功能」三段（版本、检查更新已移除）"));
            section.Lines.Add(AboutLine.Item("修复：点「类型」列排序后文件跑到目录前面"));

            return section;
        }

        #endregion

        #region vi 快捷键

        private static AboutSection BuildVimShortcuts()
        {
            AboutSection section = new AboutSection
            {
                Title = "常用快捷键 · vi / vim",
                Hint = "默认在「命令模式」下输入下面的按键；插入完记得按 Esc 回到命令模式"
            };

            section.Lines.Add(AboutLine.Header("模式切换"));
            section.Lines.Add(AboutLine.Pair("i", "在光标前插入"));
            section.Lines.Add(AboutLine.Pair("a", "在光标后插入"));
            section.Lines.Add(AboutLine.Pair("I / A", "行首插入 / 行尾插入"));
            section.Lines.Add(AboutLine.Pair("o / O", "下方新起一行 / 上方新起一行"));
            section.Lines.Add(AboutLine.Pair("Esc", "回到命令模式"));
            section.Lines.Add(AboutLine.Pair(":", "进入命令行模式（保存、替换、设置等）"));
            section.Lines.Add(AboutLine.Pair("v / V / Ctrl+V", "字符可视 / 行可视 / 块可视"));

            section.Lines.Add(AboutLine.Header("光标移动"));
            section.Lines.Add(AboutLine.Pair("h  j  k  l", "左 下 上 右"));
            section.Lines.Add(AboutLine.Pair("0  /  ^  /  $", "行首 / 行首第一个非空字符 / 行尾"));
            section.Lines.Add(AboutLine.Pair("gg  /  G", "文件开头 / 文件结尾"));
            section.Lines.Add(AboutLine.Pair("行号 + G", "跳到指定行（例如 100G）"));
            section.Lines.Add(AboutLine.Pair("w  /  b", "下一个词首 / 上一个词首"));
            section.Lines.Add(AboutLine.Pair("Ctrl+f  /  Ctrl+b", "向下翻页 / 向上翻页"));
            section.Lines.Add(AboutLine.Pair("%", "在配对的括号之间跳转"));

            section.Lines.Add(AboutLine.Header("编辑"));
            section.Lines.Add(AboutLine.Pair("x", "删除光标处字符"));
            section.Lines.Add(AboutLine.Pair("dd  /  5dd", "删除整行 / 删除 5 行"));
            section.Lines.Add(AboutLine.Pair("yy  /  5yy", "复制整行 / 复制 5 行"));
            section.Lines.Add(AboutLine.Pair("p  /  P", "粘贴到光标后 / 光标前"));
            section.Lines.Add(AboutLine.Pair("u  /  Ctrl+r", "撤销 / 重做"));
            section.Lines.Add(AboutLine.Pair("r + 字符", "把光标处字符替换成指定字符"));
            section.Lines.Add(AboutLine.Pair("cc  /  cw", "改写整行 / 改写一个词"));
            section.Lines.Add(AboutLine.Pair("J", "把下一行合并到当前行"));
            section.Lines.Add(AboutLine.Pair(">>  /  <<", "整行右缩进 / 左缩进"));
            section.Lines.Add(AboutLine.Pair("gg=G", "全文自动缩进（改配置文件后很有用）"));

            section.Lines.Add(AboutLine.Header("查找与替换"));
            section.Lines.Add(AboutLine.Pair("/要查找的内容", "向下查找"));
            section.Lines.Add(AboutLine.Pair("?要查找的内容", "向上查找"));
            section.Lines.Add(AboutLine.Pair("n  /  N", "下一个 / 上一个匹配"));
            section.Lines.Add(AboutLine.Pair(":%s/原内容/新内容/g", "全文替换"));
            section.Lines.Add(AboutLine.Pair(":s/原内容/新内容/g", "只替换当前行"));
            section.Lines.Add(AboutLine.Pair(":noh", "取消搜索高亮"));

            section.Lines.Add(AboutLine.Header("保存与退出"));
            section.Lines.Add(AboutLine.Pair(":w", "保存"));
            section.Lines.Add(AboutLine.Pair(":q", "退出"));
            section.Lines.Add(AboutLine.Pair(":wq  或  ZZ", "保存并退出"));
            section.Lines.Add(AboutLine.Pair(":q!", "不保存强制退出"));
            section.Lines.Add(AboutLine.Pair(":wq!  或  :x", "强制保存并退出 / 有改动才保存并退出"));

            section.Lines.Add(AboutLine.Header("常用设置"));
            section.Lines.Add(AboutLine.Pair(":set nu  /  :set nonu", "显示行号 / 关闭行号"));
            section.Lines.Add(AboutLine.Pair(":set paste", "粘贴前置位，避免自动缩进打乱内容"));
            section.Lines.Add(AboutLine.Pair(":!命令", "暂时执行一条 shell 命令"));

            return section;
        }

        #endregion

        #region Linux 命令行快捷键

        private static AboutSection BuildShellShortcuts()
        {
            AboutSection section = new AboutSection
            {
                Title = "常用快捷键 · Linux 命令行",
                Hint = "适用于 bash / zsh 等使用 readline 的 shell。注意：vi 里不能用下面这些（vi 用上面那张表）"
            };

            section.Lines.Add(AboutLine.Header("光标移动"));
            section.Lines.Add(AboutLine.Pair("Ctrl + A", "光标移到行首"));
            section.Lines.Add(AboutLine.Pair("Ctrl + E", "光标移到行尾"));
            section.Lines.Add(AboutLine.Pair("Ctrl + B  /  Ctrl + F", "后退一个字符 / 前进一个字符"));
            section.Lines.Add(AboutLine.Pair("Alt + B  /  Alt + F", "按词后退 / 按词前进"));
            section.Lines.Add(AboutLine.Pair("Ctrl + XX", "在行首与光标位置之间来回切换"));

            section.Lines.Add(AboutLine.Header("编辑与删除"));
            section.Lines.Add(AboutLine.Pair("Ctrl + U", "删除光标到行首"));
            section.Lines.Add(AboutLine.Pair("Ctrl + K", "删除光标到行尾"));
            section.Lines.Add(AboutLine.Pair("Ctrl + W", "删除光标前的一个词"));
            section.Lines.Add(AboutLine.Pair("Alt + D", "删除光标后的一个词"));
            section.Lines.Add(AboutLine.Pair("Ctrl + Y", "粘贴刚才被 Ctrl+U/K/W 删掉的内容"));
            section.Lines.Add(AboutLine.Pair("Ctrl + T", "交换光标处与前一个字符"));
            section.Lines.Add(AboutLine.Pair("Alt + T", "交换相邻两个词"));
            section.Lines.Add(AboutLine.Pair("Ctrl + L", "清屏（等同 clear，但保留当前命令）"));
            section.Lines.Add(AboutLine.Pair("Ctrl + D", "删除光标处字符；空行时表示退出登录"));

            section.Lines.Add(AboutLine.Header("历史命令"));
            section.Lines.Add(AboutLine.Pair("↑  /  ↓  或 Ctrl+P / Ctrl+N", "上一条 / 下一条历史"));
            section.Lines.Add(AboutLine.Pair("Ctrl + R", "反向搜索历史（继续按继续往前找，回车执行）"));
            section.Lines.Add(AboutLine.Pair("Ctrl + G", "退出历史搜索，回到原来的输入"));
            section.Lines.Add(AboutLine.Pair("!!", "重复上一条命令"));
            section.Lines.Add(AboutLine.Pair("!$", "取上一条命令的最后一个参数"));
            section.Lines.Add(AboutLine.Pair("!编号", "执行 history 里对应编号的命令"));
            section.Lines.Add(AboutLine.Pair("history | tail -50", "看最近 50 条历史"));

            section.Lines.Add(AboutLine.Header("补全"));
            section.Lines.Add(AboutLine.Pair("Tab", "补全命令或路径；按两下列出全部候选"));
            section.Lines.Add(AboutLine.Pair("Alt + .  或  Esc .", "插入上一条命令的最后一个参数"));

            section.Lines.Add(AboutLine.Header("运行控制"));
            section.Lines.Add(AboutLine.Pair("Ctrl + C", "中断当前命令"));
            section.Lines.Add(AboutLine.Pair("Ctrl + Z", "把当前命令挂起到后台，再用 bg / fg 恢复"));
            section.Lines.Add(AboutLine.Pair("Ctrl + S  /  Ctrl + Q", "暂停输出 / 恢复输出（屏幕像卡住时按 Ctrl+Q）"));
            section.Lines.Add(AboutLine.Pair("Ctrl + D", "发送 EOF，结束当前输入"));

            section.Lines.Add(AboutLine.Header("在本程序终端里复制粘贴"));
            section.Lines.Add(AboutLine.Pair("Ctrl + Insert", "复制选中内容（PuTTY 默认快捷键）"));
            section.Lines.Add(AboutLine.Pair("Shift + Insert", "粘贴（PuTTY 默认快捷键）"));
            section.Lines.Add(AboutLine.Item("在 vi 里粘贴前建议先 :set paste，否则自动缩进会把内容改乱；普通模式下粘贴的多字符可能被当成 vi 命令")); 

            return section;
        }

        #endregion
    }
}
