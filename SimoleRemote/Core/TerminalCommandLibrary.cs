using System.Collections.Generic;

namespace SimpleRemote.Core
{
    /// <summary>一条常用命令：菜单里显示 Name，点击后把 Text 插入终端（不回车，留给用户改占位符）</summary>
    public sealed class TerminalCommand
    {
        public string Name;
        public string Text;

        public TerminalCommand(string name, string text)
        {
            Name = name;
            Text = text;
        }
    }

    /// <summary>一组常用命令</summary>
    public sealed class TerminalCommandCategory
    {
        public string Name;
        /// <summary>该组的使用提示（显示在子菜单顶部，灰色不可点击）</summary>
        public string Hint;
        public List<TerminalCommand> Commands = new List<TerminalCommand>();

        public TerminalCommandCategory(string name)
        {
            Name = name;
        }

        public TerminalCommandCategory HintText(string hint)
        {
            Hint = hint;
            return this;
        }

        public TerminalCommandCategory Add(string name, string text)
        {
            Commands.Add(new TerminalCommand(name, text));
            return this;
        }
    }

    /// <summary>
    /// 终端右键「常用命令」用的命令库。
    ///
    /// 约定：
    /// 1. 只插入命令文本，**不自动回车**——命令里带中文占位符，用户改完再回车；
    /// 2. 占位符统一用中文名词（路径 / 目标文件 / 要查找的内容 …），一眼能看出要换什么；
    /// 3. 危险命令（rm -rf 等）照常给出，但保留 -i 交互确认的写法更稳妥的地方就用 -i。
    /// </summary>
    public static class TerminalCommandLibrary
    {
        public static List<TerminalCommandCategory> Build()
        {
            List<TerminalCommandCategory> list = new List<TerminalCommandCategory>();

            list.Add(new TerminalCommandCategory("文件与目录")
                .Add("查看当前目录", "pwd")
                .Add("列出详细内容", "ls -lh")
                .Add("列出全部（含隐藏）", "ls -lah")
                .Add("切换目录", "cd 目标目录")
                .Add("回到上一次目录", "cd -")
                .Add("复制目录", "cp -r 源目录 目标目录")
                .Add("移动/重命名", "mv 源路径 目标路径")
                .Add("创建多级目录", "mkdir -p 目录路径")
                .Add("删除文件（确认）", "rm -i 文件路径")
                .Add("删除目录（确认）", "rm -ri 目录路径")
                .Add("创建软链接", "ln -s 真实路径 链接路径")
                .Add("查看目录大小", "du -sh 目录路径")
                .Add("按大小排序看子目录", "du -sh * | sort -rh | head -20"));

            list.Add(new TerminalCommandCategory("查看与编辑")
                .Add("查看全文", "cat 文件路径")
                .Add("分页查看", "less 文件路径")
                .Add("查看前 50 行", "head -n 50 文件路径")
                .Add("实时跟踪末尾", "tail -f 文件路径")
                .Add("查看末尾 200 行", "tail -n 200 文件路径")
                .Add("行数/字数统计", "wc -l 文件路径")
                .Add("vim 编辑", "vim 文件路径")
                .Add("查看文件类型", "file 文件路径"));

            list.Add(new TerminalCommandCategory("搜索与文本处理")
                .Add("按内容递归搜索", "grep -rn \"要查找的内容\" 目录路径")
                .Add("忽略大小写搜索", "grep -rni \"要查找的内容\" 目录路径")
                .Add("只列出匹配的文件名", "grep -rl \"要查找的内容\" 目录路径")
                .Add("按文件名查找", "find 目录路径 -name \"文件名或通配符\"")
                .Add("查找 7 天前的文件", "find 目录路径 -type f -mtime +7")
                .Add("按大小查找", "find 目录路径 -type f -size +100M")
                .Add("sed 替换（预览）", "sed 's/要替换的内容/替换成的内容/g' 文件路径")
                .Add("sed 替换（直接改文件）", "sed -i 's/要替换的内容/替换成的内容/g' 文件路径")
                .Add("sed 删除含某内容的行", "sed -i '/要删除的内容/d' 文件路径")
                .Add("awk 取某一列", "awk '{print $1}' 文件路径")
                .Add("去重计数", "sort 文件路径 | uniq -c | sort -rn")
                .Add("列转行/按行号插入", "sed -i '指定行号i\\要插入的内容' 文件路径"));

            list.Add(new TerminalCommandCategory("权限与属主")
                .Add("修改权限（递归）", "chmod -R 755 路径")
                .Add("仅文件加执行位", "chmod +x 文件路径")
                .Add("修改属主与属组", "chown 用户名:组名 路径")
                .Add("修改属主（递归）", "chown -R 用户名:组名 目录路径")
                .Add("查看当前用户", "id")
                .Add("查看文件的权限与属主", "ls -l 文件路径"));

            list.Add(new TerminalCommandCategory("压缩与解压")
                .Add("tar 打包压缩", "tar -czf 压缩包名.tar.gz 目录路径")
                .Add("tar 解压", "tar -xzf 压缩包.tar.gz -C 目标目录")
                .Add("tar 查看内容", "tar -tzf 压缩包.tar.gz")
                .Add("zip 压缩", "zip -r 压缩包名.zip 目录路径")
                .Add("unzip 解压", "unzip 压缩包.zip -d 目标目录"));

            list.Add(new TerminalCommandCategory("进程与服务")
                .Add("查看全部进程", "ps -ef | grep 进程关键字")
                .Add("实时资源占用", "top")
                .Add("结束进程", "kill -9 进程号")
                .Add("按名字杀进程", "pkill -f 进程关键字")
                .Add("服务状态", "systemctl status 服务名")
                .Add("重启服务", "systemctl restart 服务名")
                .Add("开机自启", "systemctl enable 服务名")
                .Add("查看服务日志", "journalctl -u 服务名 -n 200 --no-pager")
                .Add("查看系统日志尾部", "journalctl -xe")
                .Add("查看某服务是否在听端口", "ss -tunlp | grep 端口或进程名"));

            list.Add(new TerminalCommandCategory("网络与端口")
                .Add("查看本机 IP", "ip addr")
                .Add("查看路由", "ip route")
                .Add("查看监听端口", "ss -tunlp")
                .Add("探测端口连通性", "telnet 目标主机 端口")
                .Add("测试 HTTP 接口", "curl -i \"请求地址\"")
                .Add("下载文件", "wget -O 保存文件名 \"下载地址\"")
                .Add("scp 上传", "scp 本地文件 用户名@主机:/目标目录")
                .Add("ssh 登录", "ssh 用户名@主机")
                .Add("DNS 解析", "nslookup 域名"));

            list.Add(new TerminalCommandCategory("磁盘与内存")
                .Add("磁盘使用率", "df -h")
                .Add("内存使用", "free -m")
                .Add("inode 使用率", "df -i")
                .Add("找出最大的 10 个文件", "du -ah 目录路径 | sort -rh | head -10")
                .Add("查看 IO 状态", "iostat -x 1 3"));

            list.Add(new TerminalCommandCategory("用户与登录")
                .Add("当前登录用户", "whoami")
                .Add("在线用户", "who")
                .Add("最近登录记录", "last -n 20")
                .Add("切换用户", "su - 用户名")
                .Add("提权执行", "sudo 命令")
                .Add("改密码", "passwd 用户名"));

            list.Add(new TerminalCommandCategory("软件包")
                .Add("yum 安装", "yum install -y 软件包名")
                .Add("yum 卸载", "yum remove 软件包名")
                .Add("yum 查询已安装", "yum list installed | grep 软件包名")
                .Add("apt 更新索引", "apt-get update")
                .Add("apt 安装", "apt-get install -y 软件包名")
                .Add("rpm 查询", "rpm -qa | grep 软件包名"));

            list.Add(new TerminalCommandCategory("系统信息")
                .Add("内核与架构", "uname -a")
                .Add("发行版版本", "cat /etc/os-release")
                .Add("运行时长与负载", "uptime")
                .Add("当前时间与时区", "date")
                .Add("历史命令", "history | tail -50")
                .Add("定时任务", "crontab -l"));

            list.Add(BuildVimCommands());

            return list;
        }

        /// <summary>
        /// 在 vi / vim 里用的命令。
        ///
        /// 关键设计：**每一条都以 ":" 开头**。
        /// 终端分不清"键入"和"粘贴"，在 vi 的普通模式里粘进去的字符会被当成 vi 命令；
        /// 但只要第一个字符是 ":"，vi 会先进入命令行模式，后面的字符就都当普通文本了，
        /// 到头来一样是"把命令敲到命令行上"，不会误触发编辑动作。
        /// 所以这里刻意**不放** gg=G、dd 这类纯普通模式按键序列（一粘就直接执行，太危险）。
        /// </summary>
        private static TerminalCommandCategory BuildVimCommands()
        {
            return new TerminalCommandCategory("vi / vim 命令（在 vi 里用）")
                .HintText("先按 Esc 回到命令模式再选；插入后自己按回车执行")
                .Add("保存 :w", ":w")
                .Add("保存并退出 :wq", ":wq")
                .Add("不保存强制退出 :q!", ":q!")
                .Add("取消搜索高亮 :noh", ":noh")
                .Add("显示行号 :set nu", ":set nu")
                .Add("粘贴前置位 :set paste", ":set paste")
                .Add("关闭粘贴模式 :set nopaste", ":set nopaste")
                .Add("跳到指定行 :行号", ":行号")
                .Add("全文替换 :%s/原内容/新内容/g", ":%s/原内容/新内容/g")
                .Add("当前行替换 :s/原内容/新内容/g", ":s/原内容/新内容/g")
                .Add("删除含某内容的行 :g/内容/d", ":g/要删除的内容/d")
                .Add("全文自动缩进（回车即执行）", ":normal gg=G")
                .Add("执行 shell 命令 :!命令", ":!命令")
                .Add("读取文件到当前行 :r 文件名", ":r 文件名")
                .Add("保存到另一文件 :w 文件名", ":w 文件名");
        }
    }
}
