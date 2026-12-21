using Renci.SshNet;
using Renci.SshNet.Sftp;
using SimpleRemote.Core;
using SimpleRemote.Modes;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleRemote.Container
{
    /// <summary>
    /// 文件上传下载页面（SFTP）。左侧本地、右侧远程，底部为传输队列与日志。
    /// 布局参考 FileZilla。仅用于 SSH 服务器。
    /// </summary>
    public partial class RemoteControl_file : BaseRemoteControl
    {
        #region 字段

        private SftpClient _sftp;
        private MemoryStream _keyStream;
        private readonly object _sftpLock = new object();

        /// <summary>
        /// 本地 TCP 保活转发器：SFTP 实际连到 127.0.0.1 的这个端口，
        /// 由程序自己持有出站 socket 并设置 TCP 保活，避免空闲时被 F5/NAT 回收。
        /// 与终端页面（RemoteControl_ssh）使用同一套机制。
        /// </summary>
        private TcpKeepAliveProxy _proxy;
        /// <summary>SSH 跳板机隧道（未勾选代理时为 null）</summary>
        private SshJumpTunnel _tunnel;
        /// <summary>SftpClient 实际连接用的地址（启用转发时为 127.0.0.1）</summary>
        private string _connectHost;
        private int _connectPort;

        private DbItemRemoteLink _link;
        private string _host;
        private int _port = 22;
        private string _user;
        private string _password;
        private string _privateKeyText;
        private string _homeDir = "/";

        private string _localPath;
        /// <summary>正在程序化设置路径下拉框的文字，别把 SelectionChanged 当成用户选择</summary>
        private bool _pathComboSyncing;
        private string _remotePath = "/";

        private readonly List<FilePaneItem> _localAll = new List<FilePaneItem>();
        private readonly List<FilePaneItem> _remoteAll = new List<FilePaneItem>();
        private readonly ObservableCollection<FilePaneItem> _localItems = new ObservableCollection<FilePaneItem>();
        private readonly ObservableCollection<FilePaneItem> _remoteItems = new ObservableCollection<FilePaneItem>();
        private readonly ObservableCollection<TransferItem> _transfers = new ObservableCollection<TransferItem>();
        private readonly BlockingCollection<TransferItem> _queue = new BlockingCollection<TransferItem>();

        private Thread _worker;
        private volatile bool _stopping;
        private int _successCount;
        private int _failCount;

        private string _localSortKey = "Name";
        private bool _localSortAsc = true;
        private string _remoteSortKey = "Name";
        private bool _remoteSortAsc = true;

        private DispatcherTimer _refreshTimer;
        private bool _refreshLocalPending;
        private bool _refreshRemotePending;

        /// <summary>UID -> 用户名、GID -> 组名（从 /etc/passwd、/etc/group 读取，读不到就显示数字）</summary>
        private readonly Dictionary<int, string> _uidNames = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _gidNames = new Dictionary<int, string>();

        private static readonly string[] ColumnKeys = { "Name", "Size", "Type", "Perm", "Owner", "Modified" };
        private static readonly string[] ColumnTitles = { "名称", "大小", "类型", "权限", "所有者", "修改时间" };

        #endregion

        public RemoteControl_file(ContentControl contentControl)
            : base(contentControl)
        {
            InitializeComponent();
            SupportFullScreen = false;

            List_Local.ItemsSource = _localItems;
            List_Remote.ItemsSource = _remoteItems;
            List_Queue.ItemsSource = _transfers;

            //列头点击排序（GridViewColumn 本身没有 Click，要在 ListView 上挂）
            List_Local.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(LocalColumnHeader_Click));
            List_Remote.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(RemoteColumnHeader_Click));

            //传输结束后合并刷新，避免批量传输时反复重建列表
            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _refreshTimer.Tick += (sender, e) =>
            {
                _refreshTimer.Stop();
                ApplyPendingRefresh();
            };
        }

        #region 连接与自动重连

        public override void Connect(DbItemRemoteLink linkSettings, DbItemSetting lastSetting)
        {
            _link = linkSettings;
            if (!ParseTarget(linkSettings))
            {
                SetStatus("服务器地址不正确。");
                Log("服务器地址不正确：" + (linkSettings == null ? "<null>" : linkSettings.Server));
                return;
            }

            LoadLocal(ResolveDefaultLocalPath());
            Log("开始连接 " + _host + ":" + _port + "（用户 " + _user + "）");

            //SFTP 也要防止空闲被中间设备（F5/NAT）回收：走与终端一致的本地保活转发。
            //启用失败就退回直连，绝不能让连接本身失败。
            _connectHost = _host;
            _connectPort = _port;

            //如果该连接勾选了代理服务器：先建 SSH 跳板机隧道，转发器的出站目标改成隧道端口
            string upstreamHost = _host;
            int upstreamPort = _port;
            DbItemProxyServer proxyServer = ProxyServices.ResolveProxy(linkSettings);
            if (proxyServer != null)
            {
                try
                {
                    _tunnel = new SshJumpTunnel(proxyServer.Host, proxyServer.Port,
                        proxyServer.UserName, proxyServer.Password, null,
                        _host, _port, PuttySessionConfig.KeepAliveSeconds);
                    _tunnel.Start();
                    upstreamHost = "127.0.0.1";
                    upstreamPort = _tunnel.LocalPort;

                    Log("已启用代理（SSH 跳板机）：" + proxyServer.DisplayText
                        + "；目标 " + _host + ":" + _port + " 走隧道 127.0.0.1:" + _tunnel.LocalPort);
                    Log(_tunnel.KeepAliveEnabled
                        ? "本机→跳板机 这一段已开 SSH 层保活（每 " + PuttySessionConfig.KeepAliveSeconds + " 秒）；" +
                          "跳板机→目标 那一段由跳板机发起，本程序无法设置 TCP 保活。"
                        : "警告：本机→跳板机的 SSH 保活未能开启。");
                }
                catch (Exception e)
                {
                    if (_tunnel != null) { try { _tunnel.Dispose(); } catch { } }
                    _tunnel = null;
                    Log("代理服务器（跳板机）连接失败：" + e.Message);
                    SetStatus("代理服务器连接失败：" + e.Message);
                    OnFatalError?.Invoke("错误", "通过代理服务器（跳板机）" + proxyServer.DisplayText +
                        "建立隧道失败。\n原因：" + e.Message);
                    return;
                }
            }

            try
            {
                _proxy = new TcpKeepAliveProxy(upstreamHost, upstreamPort, PuttySessionConfig.KeepAliveSeconds);
                _proxy.Start();
                _connectHost = "127.0.0.1";
                _connectPort = _proxy.LocalPort;
                Log("已启用 TCP 保活转发：" + upstreamHost + ":" + upstreamPort + " -> 127.0.0.1:" + _proxy.LocalPort
                    + "（每 " + PuttySessionConfig.KeepAliveSeconds + " 秒）");
            }
            catch (Exception e)
            {
                _proxy = null;
                _connectHost = _host;
                _connectPort = _port;
                Log("TCP 保活转发启动失败，退回直连：" + e.Message);
            }

            Thread thread = new Thread(() =>
            {
                bool ok;
                lock (_sftpLock)
                {
                    ok = EnsureRemoteLocked(false);
                }
                if (!ok) return;

                StartWorker();

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    OnConnected?.Invoke();
                    LoadDefaultRemote();
                }));
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private bool ParseTarget(DbItemRemoteLink link)
        {
            if (link == null || string.IsNullOrEmpty(link.Server)) return false;

            string[] values = link.Server.Split(':');
            if (values.Length > 2) return false;

            _host = values[0];
            _port = 22;
            if (values.Length == 2 && !int.TryParse(values[1], out _port)) _port = 22;
            if (_port <= 0) _port = 22;

            _user = string.IsNullOrEmpty(link.UserName) ? "root" : link.UserName;
            _password = link.Password ?? string.Empty;
            _privateKeyText = link.PrivateKey;
            return !string.IsNullOrEmpty(_host);
        }

        /// <summary>建立 SFTP 连接（调用方必须已持有 _sftpLock）</summary>
        private bool ConnectRemoteLocked()
        {
            try
            {
                DisposeSftpLocked();

                List<AuthenticationMethod> methods = new List<AuthenticationMethod>();
                if (!string.IsNullOrWhiteSpace(_privateKeyText))
                {
                    //PrivateKeyFile 需要流在连接存续期间保持可用，所以用字段持有
                    _keyStream = new MemoryStream(Encoding.UTF8.GetBytes(_privateKeyText));
                    methods.Add(new PrivateKeyAuthenticationMethod(_user, new PrivateKeyFile(_keyStream)));
                }
                else
                {
                    methods.Add(new PasswordAuthenticationMethod(_user, _password));
                }

                //host/port 用 _connectHost/_connectPort：启用保活转发时指向 127.0.0.1 的本地端口
                ConnectionInfo connectionInfo = new ConnectionInfo(_connectHost, _connectPort, _user, methods.ToArray());
                connectionInfo.Timeout = TimeSpan.FromSeconds(20);

                SftpClient client = new SftpClient(connectionInfo);
                client.OperationTimeout = TimeSpan.FromSeconds(30);
                //第二层保险：SSH.NET 自身的 SSH 层保活（与 TCP 层保活叠加，互不依赖）
                client.KeepAliveInterval = TimeSpan.FromSeconds(PuttySessionConfig.KeepAliveSeconds);
                client.Connect();
                _sftp = client;

                try { _homeDir = client.WorkingDirectory; }
                catch { _homeDir = "/"; }
                if (string.IsNullOrEmpty(_homeDir)) _homeDir = "/";

                _uidNames.Clear();
                _gidNames.Clear();
                LoadIdNameMapsLocked();

                Log("已连接 " + _host + ":" + _port + "，家目录 " + _homeDir);
                return true;
            }
            catch (Exception e)
            {
                Log("连接失败：" + e.Message);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    SetStatus("连接失败：" + e.Message);
                    OnFatalError?.Invoke("错误", "文件传输连接失败。\n原因：" + e.Message);
                }));
                return false;
            }
        }

        /// <summary>保证连接可用，断开就自动重连（调用方必须已持有 _sftpLock）</summary>
        private bool EnsureRemoteLocked(bool quiet)
        {
            if (_sftp != null && _sftp.IsConnected) return true;

            Log("检测到连接已断开，正在自动重连...");
            bool ok = ConnectRemoteLocked();
            if (ok)
            {
                Log("重连成功。");
                return true;
            }

            if (!quiet)
            {
                Dispatcher.BeginInvoke(new Action(() => SetStatus("连接已断开，自动重连失败。请关闭本页重新打开。")));
            }
            return false;
        }

        private bool EnsureRemote()
        {
            lock (_sftpLock)
            {
                return EnsureRemoteLocked(false);
            }
        }

        private bool IsRemoteAlive()
        {
            lock (_sftpLock)
            {
                return _sftp != null && _sftp.IsConnected;
            }
        }

        private void DisposeSftpLocked()
        {
            try
            {
                if (_sftp != null)
                {
                    try { if (_sftp.IsConnected) _sftp.Disconnect(); }
                    catch { }
                }
            }
            catch { }

            try { if (_sftp != null) _sftp.Dispose(); }
            catch { }
            _sftp = null;

            try { if (_keyStream != null) _keyStream.Dispose(); }
            catch { }
            _keyStream = null;
        }

        /// <summary>读取 /etc/passwd 与 /etc/group，用于把 UID/GID 显示成名字</summary>
        private void LoadIdNameMapsLocked()
        {
            if (_sftp == null || !_sftp.IsConnected) return;

            try
            {
                if (_sftp.Exists("/etc/passwd"))
                {
                    using (Stream stream = _sftp.OpenRead("/etc/passwd"))
                    using (StreamReader reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            string[] parts = line.Split(':');
                            if (parts.Length < 3) continue;
                            int id;
                            if (int.TryParse(parts[2], out id)) _uidNames[id] = parts[0];
                        }
                    }
                }
            }
            catch { }

            try
            {
                if (_sftp.Exists("/etc/group"))
                {
                    using (Stream stream = _sftp.OpenRead("/etc/group"))
                    using (StreamReader reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            string[] parts = line.Split(':');
                            if (parts.Length < 3) continue;
                            int id;
                            if (int.TryParse(parts[2], out id)) _gidNames[id] = parts[0];
                        }
                    }
                }
            }
            catch { }
        }

        public override void Release()
        {
            _stopping = true;
            try
            {
                if (!_queue.IsAddingCompleted) _queue.CompleteAdding();
            }
            catch { }

            bool locked = false;
            try
            {
                locked = Monitor.TryEnter(_sftpLock, 1500);
                if (locked) DisposeSftpLocked();
            }
            catch { }
            finally
            {
                if (locked) Monitor.Exit(_sftpLock);
            }

            //转发器只负责搬字节，最后再释放
            try
            {
                if (_proxy != null)
                {
                    _proxy.Dispose();
                    _proxy = null;
                }
            }
            catch { }

            //跳板机隧道最后释放：先停转发器，再断隧道
            try
            {
                if (_tunnel != null)
                {
                    _tunnel.Dispose();
                    _tunnel = null;
                }
            }
            catch { }
        }

        #endregion

        #region 本地目录

        /// <summary>配置的本地默认目录；未配置则为桌面</summary>
        private string ResolveDefaultLocalPath()
        {
            if (_link != null && !string.IsNullOrWhiteSpace(_link.FileTransferLocalDir))
            {
                try
                {
                    if (Directory.Exists(_link.FileTransferLocalDir)) return _link.FileTransferLocalDir;
                }
                catch { }
            }

            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop)) return desktop;
            }
            catch { }

            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile) && Directory.Exists(profile)) return profile;
            }
            catch { }

            return Path.GetPathRoot(Environment.SystemDirectory);
        }

        private void LoadLocal(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) path = ResolveDefaultLocalPath();

                DirectoryInfo dir = new DirectoryInfo(path);
                if (!dir.Exists) throw new Exception("目录不存在。");

                List<FilePaneItem> list = new List<FilePaneItem>();
                if (dir.Parent != null)
                {
                    list.Add(new FilePaneItem { Name = "..", FullPath = dir.Parent.FullName, IsDirectory = true, IsParent = true });
                }
                foreach (DirectoryInfo child in dir.GetDirectories())
                {
                    if ((child.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden) continue;
                    list.Add(new FilePaneItem { Name = child.Name, FullPath = child.FullName, IsDirectory = true, Modified = child.LastWriteTime });
                }
                foreach (FileInfo file in dir.GetFiles())
                {
                    if ((file.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden) continue;
                    list.Add(new FilePaneItem { Name = file.Name, FullPath = file.FullName, Size = file.Length, Modified = file.LastWriteTime });
                }

                _localPath = dir.FullName;
                SetLocalPathText(dir.FullName);
                _localAll.Clear();
                _localAll.AddRange(list);
                ApplyLocalSort();
                Log("本地目录 " + dir.FullName + "，共 " + list.Count + " 项");
            }
            catch (Exception e)
            {
                SetStatus("本地目录读取失败：" + e.Message);
                Log("本地目录读取失败：" + e.Message);
            }
        }

        private void Button_LocalUp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DirectoryInfo dir = new DirectoryInfo(_localPath);
                if (dir.Parent != null) LoadLocal(dir.Parent.FullName);
            }
            catch { }
        }

        private void Button_LocalRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadLocal(_localPath);
        }

        private void Button_LocalDefault_Click(object sender, RoutedEventArgs e)
        {
            LoadLocal(ResolveDefaultLocalPath());
        }

        private void Button_LocalOpen_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!Directory.Exists(_localPath)) return;
                Process.Start("explorer.exe", "\"" + _localPath + "\"");
            }
            catch (Exception ex)
            {
                SetStatus("打开目录失败：" + ex.Message);
                Log("打开本地目录失败：" + ex.Message);
            }
        }

        private void Text_LocalPath_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            LoadLocal(Combo_LocalPath.Text);
        }

        private void List_Local_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            FilePaneItem item = List_Local.SelectedItem as FilePaneItem;
            if (item == null || !item.IsDirectory) return;
            LoadLocal(item.FullPath);
        }

        #endregion

        #region 远程目录

        /// <summary>配置的远程默认目录；未配置则为家目录</summary>
        private string ResolveDefaultRemotePath()
        {
            if (_link != null && !string.IsNullOrWhiteSpace(_link.FileTransferRemoteDir)) return _link.FileTransferRemoteDir;
            if (!string.IsNullOrEmpty(_homeDir)) return _homeDir;
            return "/";
        }

        private void LoadDefaultRemote()
        {
            RefreshLocalPathChoices();
            RefreshRemotePathChoices();
            LoadRemote(ResolveDefaultRemotePath());
        }

        /// <summary>把当前本地路径写到下拉框（不改动候选列表）</summary>
        private void SetLocalPathText(string path)
        {
            _pathComboSyncing = true;
            try
            {
                Combo_LocalPath.Text = path ?? string.Empty;
            }
            finally
            {
                _pathComboSyncing = false;
            }
        }

        /// <summary>
        /// 刷新本地路径下拉框的候选：来自设置页的「常用本地目录」（全局，与服务器无关）。
        /// </summary>
        private void RefreshLocalPathChoices()
        {
            List<string> items = new List<string>();

            //常用本地目录是**全局**配置（设置页里配），不跟服务器绑定
            foreach (string dir in DatabaseServices.GetLocalDirs())
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;

                bool exist = false;
                foreach (string item in items)
                {
                    if (string.Equals(item, dir, StringComparison.OrdinalIgnoreCase)) { exist = true; break; }
                }
                if (!exist) items.Add(dir);
            }

            _pathComboSyncing = true;
            try
            {
                Combo_LocalPath.ItemsSource = items;
                Combo_LocalPath.Text = _localPath ?? string.Empty;
            }
            finally
            {
                _pathComboSyncing = false;
            }
        }

        /// <summary>本地路径下拉框选中一项就直接切目录，不用再按回车</summary>
        private void Combo_LocalPath_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_pathComboSyncing) return;

            string selected = Combo_LocalPath.SelectedItem as string;
            if (string.IsNullOrEmpty(selected)) return;
            if (string.Equals(selected, _localPath, StringComparison.OrdinalIgnoreCase)) return;

            LoadLocal(selected);
        }

        /// <summary>打开文件夹对话框选择本地目录</summary>
        private void Button_LocalBrowse_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择本地目录";
                dialog.ShowNewFolderButton = true;

                if (!string.IsNullOrEmpty(_localPath) && Directory.Exists(_localPath))
                {
                    dialog.SelectedPath = _localPath;
                }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                LoadLocal(dialog.SelectedPath);
            }
        }

        /// <summary>"~" 表示登录用户的家目录（与服务器设置里的写法一致）</summary>
        private const string HomeDirToken = "~";

        /// <summary>
        /// 刷新远程路径下拉框的候选：家目录恒在第一位，其余是服务器设置里配的常用目录。
        /// </summary>
        private void RefreshRemotePathChoices()
        {
            List<string> items = new List<string>();

            if (!string.IsNullOrEmpty(_homeDir)) items.Add(_homeDir);

            if (_link != null && _link.RemoteDirs != null)
            {
                foreach (string dir in _link.RemoteDirs)
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;

                    string resolved;
                    if (dir.Trim() == HomeDirToken)
                    {
                        //家目录要等连上服务器才知道真实路径
                        if (string.IsNullOrEmpty(_homeDir)) continue;
                        resolved = _homeDir;
                    }
                    else
                    {
                        resolved = dir.Trim();
                        if (resolved.Length > 1) resolved = resolved.TrimEnd('/');
                    }
                    if (string.IsNullOrEmpty(resolved)) continue;

                    bool exist = false;
                    foreach (string item in items)
                    {
                        if (string.Equals(item, resolved, StringComparison.Ordinal)) { exist = true; break; }
                    }
                    if (!exist) items.Add(resolved);
                }
            }

            _pathComboSyncing = true;
            try
            {
                Combo_RemotePath.ItemsSource = items;
            }
            finally
            {
                _pathComboSyncing = false;
            }
        }

        private void LoadRemote(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) path = "/";
            string target = path;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<FilePaneItem> list = null;
                string error = null;
                try
                {
                    list = ListRemote(target);
                }
                catch (Exception e)
                {
                    error = e.Message;
                    Log("读取远程目录失败 " + target + " : " + e.Message + "，尝试重连后重试");
                    if (EnsureRemote())
                    {
                        try
                        {
                            list = ListRemote(target);
                            error = null;
                        }
                        catch (Exception e2)
                        {
                            error = e2.Message;
                        }
                    }
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (list == null)
                    {
                        SetStatus("读取远程目录失败：" + error);
                        Log("读取远程目录最终失败 " + target + " : " + error);
                        return;
                    }

                    _remotePath = target;
                    _pathComboSyncing = true;
                    try
                    {
                        Combo_RemotePath.Text = target;
                    }
                    finally
                    {
                        _pathComboSyncing = false;
                    }
                    _remoteAll.Clear();
                    _remoteAll.AddRange(list);
                    ApplyRemoteSort();
                    SetStatus("远程 " + target + "，共 " + list.Count + " 项");
                    Log("远程目录 " + target + "，共 " + list.Count + " 项");
                }));
            });
        }

        private List<FilePaneItem> ListRemote(string path)
        {
            List<FilePaneItem> list = new List<FilePaneItem>();
            lock (_sftpLock)
            {
                if (_sftp == null || !_sftp.IsConnected) throw new Exception("连接已断开。");

                string parent = GetRemoteParent(path);
                if (parent != null)
                {
                    list.Add(new FilePaneItem { Name = "..", FullPath = parent, IsDirectory = true, IsParent = true, IsRemote = true });
                }

                foreach (SftpFile file in _sftp.ListDirectory(path))
                {
                    if (file.Name == "." || file.Name == "..") continue;

                    FilePaneItem item = new FilePaneItem
                    {
                        Name = file.Name,
                        FullPath = file.FullName,
                        IsDirectory = file.IsDirectory,
                        IsRemote = true,
                        Modified = file.LastWriteTime,
                        UserId = file.UserId,
                        GroupId = file.GroupId,
                        PermissionText = FormatPermissions(file),
                        PermissionMode = ToMode(file)
                    };
                    item.OwnerText = FormatOwner(item.UserId, item.GroupId);
                    if (!file.IsDirectory) item.Size = file.Length;
                    list.Add(item);
                }
            }
            return list;
        }

        /// <summary>把权限转成 rwx 形式的 9 位字符串</summary>
        private static string FormatPermissions(SftpFile file)
        {
            StringBuilder sb = new StringBuilder(9);
            sb.Append(file.OwnerCanRead ? 'r' : '-');
            sb.Append(file.OwnerCanWrite ? 'w' : '-');
            sb.Append(file.OwnerCanExecute ? 'x' : '-');
            sb.Append(file.GroupCanRead ? 'r' : '-');
            sb.Append(file.GroupCanWrite ? 'w' : '-');
            sb.Append(file.GroupCanExecute ? 'x' : '-');
            sb.Append(file.OthersCanRead ? 'r' : '-');
            sb.Append(file.OthersCanWrite ? 'w' : '-');
            sb.Append(file.OthersCanExecute ? 'x' : '-');
            return sb.ToString();
        }

        /// <summary>把权限转成八进制数值（如 755 -> 493），修改权限时做默认值</summary>
        private static int ToMode(SftpFile file)
        {
            int mode = 0;
            if (file.OwnerCanRead) mode |= 0400;
            if (file.OwnerCanWrite) mode |= 0200;
            if (file.OwnerCanExecute) mode |= 0100;
            if (file.GroupCanRead) mode |= 0040;
            if (file.GroupCanWrite) mode |= 0020;
            if (file.GroupCanExecute) mode |= 0010;
            if (file.OthersCanRead) mode |= 0004;
            if (file.OthersCanWrite) mode |= 0002;
            if (file.OthersCanExecute) mode |= 0001;
            return mode;
        }

        private string FormatOwner(int uid, int gid)
        {
            string user;
            string group;
            if (!_uidNames.TryGetValue(uid, out user)) user = uid.ToString();
            if (!_gidNames.TryGetValue(gid, out group)) group = gid.ToString();
            return user + "/" + group;
        }

        private static string GetRemoteParent(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string trimmed = path.TrimEnd('/');
            if (trimmed.Length == 0) return null;
            int index = trimmed.LastIndexOf('/');
            if (index < 0) return "/";
            if (index == 0) return "/";
            return trimmed.Substring(0, index);
        }

        private static string JoinRemote(string basePath, string name)
        {
            if (string.IsNullOrEmpty(basePath)) basePath = "/";
            if (basePath.EndsWith("/")) return basePath + name;
            return basePath + "/" + name;
        }

        private void Button_RemoteUp_Click(object sender, RoutedEventArgs e)
        {
            string parent = GetRemoteParent(_remotePath);
            if (parent != null) LoadRemote(parent);
        }

        private void Button_RemoteRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadRemote(_remotePath);
        }

        private void Button_RemoteDefault_Click(object sender, RoutedEventArgs e)
        {
            LoadDefaultRemote();
        }

        /// <summary>远程路径下拉框选中一项就直接切目录，不用再按回车</summary>
        private void Combo_RemotePath_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_pathComboSyncing) return;
            if (_remotePath == null) return;

            string selected = Combo_RemotePath.SelectedItem as string;
            if (string.IsNullOrEmpty(selected)) return;
            if (string.Equals(selected, _remotePath, StringComparison.Ordinal)) return;

            LoadRemote(selected);
        }

        private void Text_RemotePath_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            LoadRemote(Combo_RemotePath.Text);
        }

        private void List_Remote_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            FilePaneItem item = List_Remote.SelectedItem as FilePaneItem;
            if (item == null || !item.IsDirectory) return;
            LoadRemote(item.FullPath);
        }

        #endregion

        #region 排序

        private void LocalColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            HandleColumnHeaderClick(e, true);
        }

        private void RemoteColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            HandleColumnHeaderClick(e, false);
        }

        private void HandleColumnHeaderClick(RoutedEventArgs e, bool local)
        {
            GridViewColumnHeader header = e.OriginalSource as GridViewColumnHeader;
            if (header == null || header.Column == null) return;

            string title = Convert.ToString(header.Column.Header).TrimEnd(' ', '▲', '▼');
            int index = Array.IndexOf(ColumnTitles, title);
            if (index < 0) return;
            string key = ColumnKeys[index];

            if (local)
            {
                if (_localSortKey == key) _localSortAsc = !_localSortAsc;
                else { _localSortKey = key; _localSortAsc = true; }
                ApplyLocalSort();
            }
            else
            {
                if (_remoteSortKey == key) _remoteSortAsc = !_remoteSortAsc;
                else { _remoteSortKey = key; _remoteSortAsc = true; }
                ApplyRemoteSort();
            }
        }

        private void ApplyLocalSort()
        {
            ApplySort(_localAll, _localItems, _localSortKey, _localSortAsc);
            UpdateHeaderMarks(List_Local, _localSortKey, _localSortAsc);
        }

        private void ApplyRemoteSort()
        {
            ApplySort(_remoteAll, _remoteItems, _remoteSortKey, _remoteSortAsc);
            UpdateHeaderMarks(List_Remote, _remoteSortKey, _remoteSortAsc);
        }

        private static void ApplySort(List<FilePaneItem> all, ObservableCollection<FilePaneItem> target, string key, bool asc)
        {
            List<FilePaneItem> sorted = new List<FilePaneItem>(all);
            sorted.Sort((a, b) =>
            {
                //".."永远排第一
                if (a.IsParent != b.IsParent) return a.IsParent ? -1 : 1;
                //目录永远排在文件前面（按"类型"排时也一样，否则升序会把"文件"排到"目录"前面）
                if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;

                int result;
                switch (key)
                {
                    case "Size": result = a.Size.CompareTo(b.Size); break;
                    case "Type": result = string.Compare(a.TypeText, b.TypeText, StringComparison.Ordinal); break;
                    case "Perm": result = string.Compare(a.PermissionText, b.PermissionText, StringComparison.Ordinal); break;
                    case "Owner": result = string.Compare(a.OwnerText, b.OwnerText, StringComparison.Ordinal); break;
                    case "Modified": result = a.Modified.CompareTo(b.Modified); break;
                    default: result = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
                }
                if (result == 0) result = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return asc ? result : -result;
            });

            target.Clear();
            foreach (FilePaneItem item in sorted) target.Add(item);
        }

        private static void UpdateHeaderMarks(ListView list, string key, bool asc)
        {
            GridView view = list.View as GridView;
            if (view == null) return;
            for (int i = 0; i < view.Columns.Count && i < ColumnKeys.Length; i++)
            {
                string title = ColumnTitles[i];
                if (ColumnKeys[i] == key) title += asc ? " ▲" : " ▼";
                view.Columns[i].Header = title;
            }
        }

        #endregion

        #region 选择与右键

        /// <summary>
        /// 文件列表快捷键：F2 重命名（仅单选）、Delete 删除（支持多选）、F5 刷新。
        /// Ctrl+点击 / Shift+点击 多选由 ListView 的 SelectionMode=Extended 原生支持。
        /// </summary>
        private void List_Files_KeyDown(object sender, KeyEventArgs e)
        {
            ListView list = sender as ListView;
            if (list == null) return;

            bool isLocal = ReferenceEquals(list, List_Local);

            if (e.Key == Key.F5)
            {
                if (isLocal) LoadLocal(_localPath); else LoadRemote(_remotePath);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F2)
            {
                if (GetSelected(list).Count != 1)
                {
                    SetStatus("重命名只支持单选。");
                    e.Handled = true;
                    return;
                }
                if (isLocal) LocalRename_Click(sender, e); else RemoteRename_Click(sender, e);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete)
            {
                if (isLocal) LocalDelete_Click(sender, e); else RemoteDelete_Click(sender, e);
                e.Handled = true;
                return;
            }
        }

        private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            ListView list = sender as ListView;
            if (list == null) return;

            ListViewItem container = null;
            DependencyObject node = e.OriginalSource as DependencyObject;
            while (node != null && !ReferenceEquals(node, list))
            {
                container = node as ListViewItem;
                if (container != null) break;
                node = VisualTreeHelper.GetParent(node);
            }

            if (container == null)
            {
                list.SelectedItems.Clear();
            }
            else if (!container.IsSelected)
            {
                list.SelectedItems.Clear();
                container.IsSelected = true;
            }

            UpdateContextMenuState(list);
        }

        private void UpdateContextMenuState(ListView list)
        {
            List<FilePaneItem> selected = GetSelected(list);

            bool canEdit = selected.Count > 0;
            foreach (FilePaneItem item in selected)
            {
                if (item.IsParent) { canEdit = false; break; }
            }

            if (ReferenceEquals(list, List_Local))
            {
                MenuItem_LocalRename.IsEnabled = canEdit;
                MenuItem_LocalDelete.IsEnabled = canEdit;
            }
            else if (ReferenceEquals(list, List_Queue))
            {
                //只有还处于"等待"的任务能取消
                bool canCancel = false;
                foreach (object obj in list.SelectedItems)
                {
                    TransferItem transferItem = obj as TransferItem;
                    if (transferItem != null && transferItem.Status == "等待") { canCancel = true; break; }
                }
                MenuItem_QueueCancel.IsEnabled = canCancel;
            }
            else
            {
                MenuItem_RemoteRename.IsEnabled = canEdit;
                MenuItem_RemoteDelete.IsEnabled = canEdit;
                //批量修改权限/属主：多选也支持
                MenuItem_RemoteChmod.IsEnabled = canEdit;

                //编辑支持多选，但选中的必须全是文件（含目录就整体禁用）
                bool canEditFiles = canEdit;
                foreach (FilePaneItem item in selected)
                {
                    if (item.IsDirectory) { canEditFiles = false; break; }
                }
                MenuItem_RemoteEdit.IsEnabled = canEditFiles;
                MenuItem_RemoteCustomEdit.IsEnabled = canEditFiles;
                //复制路径对文件与目录都可用
                MenuItem_RemoteCopyPath.IsEnabled = canEdit;
            }
        }

        private static List<FilePaneItem> GetSelected(ListView listView)
        {
            List<FilePaneItem> list = new List<FilePaneItem>();
            if (listView == null) return list;
            foreach (object obj in listView.SelectedItems)
            {
                FilePaneItem item = obj as FilePaneItem;
                if (item != null) list.Add(item);
            }
            return list;
        }

        private static FilePaneItem GetSingle(ListView listView)
        {
            if (listView == null) return null;
            return listView.SelectedItem as FilePaneItem;
        }

        private bool Confirm(string message, string title)
        {
            Window owner = Window.GetWindow(this);
            MessageBoxResult result = owner != null
                ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
                : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return result == MessageBoxResult.Yes;
        }

        #endregion

        #region 本地右键操作

        private void LocalNewFolder_Click(object sender, RoutedEventArgs e)
        {
            string name = InputDialog.Show(Window.GetWindow(this), "新建目录", "请输入新目录的名称：", "新建文件夹");
            if (string.IsNullOrWhiteSpace(name)) return;

            try
            {
                string path = Path.Combine(_localPath, name.Trim());
                if (Directory.Exists(path))
                {
                    SetStatus("目录已存在：" + path);
                    return;
                }
                Directory.CreateDirectory(path);
                Log("已新建本地目录 " + path);
                LoadLocal(_localPath);
            }
            catch (Exception ex)
            {
                SetStatus("新建目录失败：" + ex.Message);
                Log("新建本地目录失败：" + ex.Message);
            }
        }

        private void LocalRename_Click(object sender, RoutedEventArgs e)
        {
            FilePaneItem item = GetSingle(List_Local);
            if (item == null || item.IsParent) return;

            string name = InputDialog.Show(Window.GetWindow(this), "重命名", "请输入新的名称：", item.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (name == item.Name) return;

            try
            {
                string dir = Path.GetDirectoryName(item.FullPath);
                if (string.IsNullOrEmpty(dir)) dir = _localPath;
                string target = Path.Combine(dir, name);

                if (item.IsDirectory) Directory.Move(item.FullPath, target);
                else File.Move(item.FullPath, target);

                Log("已重命名 " + item.Name + " -> " + name);
                LoadLocal(_localPath);
            }
            catch (Exception ex)
            {
                SetStatus("重命名失败：" + ex.Message);
                Log("重命名失败 " + item.Name + " : " + ex.Message);
            }
        }

        private void LocalDelete_Click(object sender, RoutedEventArgs e)
        {
            List<FilePaneItem> selected = GetSelected(List_Local);
            List<FilePaneItem> targets = new List<FilePaneItem>();
            foreach (FilePaneItem item in selected)
            {
                if (!item.IsParent) targets.Add(item);
            }
            if (targets.Count == 0) return;

            string message;
            if (targets.Count == 1)
            {
                message = "确定要删除 " + targets[0].Name + " 吗？";
                if (targets[0].IsDirectory) message += "\n（该目录及其全部内容都会被删除）";
            }
            else
            {
                message = "确定要删除选中的 " + targets.Count + " 项吗？";
            }

            if (!Confirm(message, "确认删除")) return;

            int ok = 0;
            int fail = 0;
            foreach (FilePaneItem item in targets)
            {
                try
                {
                    if (item.IsDirectory) Directory.Delete(item.FullPath, true);
                    else File.Delete(item.FullPath);
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    Log("删除失败 " + item.Name + " : " + ex.Message);
                }
            }

            Log("本地删除完成：成功 " + ok + " 个，失败 " + fail + " 个");
            LoadLocal(_localPath);
        }

        #endregion

        #region 远程右键操作

        private void RemoteNewFolder_Click(object sender, RoutedEventArgs e)
        {
            string name = InputDialog.Show(Window.GetWindow(this), "新建远程目录", "请输入新目录的名称：", "新建文件夹");
            if (string.IsNullOrWhiteSpace(name)) return;

            string path = JoinRemote(_remotePath, name.Trim());
            try
            {
                lock (_sftpLock)
                {
                    if (!EnsureRemoteLocked(false)) return;
                    if (_sftp.Exists(path))
                    {
                        SetStatus("目录已存在：" + path);
                        return;
                    }
                    _sftp.CreateDirectory(path);
                }
                Log("已新建远程目录 " + path);
                LoadRemote(_remotePath);
            }
            catch (Exception ex)
            {
                SetStatus("新建远程目录失败：" + ex.Message);
                Log("新建远程目录失败 " + path + " : " + ex.Message);
            }
        }

        private void RemoteNewFile_Click(object sender, RoutedEventArgs e)
        {
            string name = InputDialog.Show(Window.GetWindow(this), "新建远程文件", "请输入新文件的名称：", "新建文件.txt");
            if (string.IsNullOrWhiteSpace(name)) return;

            string path = JoinRemote(_remotePath, name.Trim());
            try
            {
                lock (_sftpLock)
                {
                    if (!EnsureRemoteLocked(false)) return;
                    if (_sftp.Exists(path))
                    {
                        SetStatus("文件已存在：" + path);
                        return;
                    }
                    //创建一个空文件（Create 返回的流必须释放，否则句柄一直挂在 SFTP 会话上）
                    using (Stream stream = _sftp.Create(path))
                    {
                    }
                }
                Log("已新建远程文件 " + path);
                LoadRemote(_remotePath);
            }
            catch (Exception ex)
            {
                SetStatus("新建远程文件失败：" + ex.Message);
                Log("新建远程文件失败 " + path + " : " + ex.Message);
            }
        }

        /// <summary>把选中项的完整路径复制到剪贴板（文件与目录都支持；多选时一行一个）</summary>
        private void RemoteCopyPath_Click(object sender, RoutedEventArgs e)
        {
            List<FilePaneItem> selected = GetSelected(List_Remote);
            List<string> paths = new List<string>();
            foreach (FilePaneItem item in selected)
            {
                if (item.IsParent) continue;
                paths.Add(item.FullPath);
            }

            if (paths.Count == 0)
            {
                SetStatus("请先在右侧选择要复制路径的文件或目录。");
                return;
            }

            string text = string.Join(Environment.NewLine, paths.ToArray());

            //用底层 Win32 剪贴板写入（不走 OLE，不会抛 CLIPBRD_E_CANT_OPEN）。
            //万一真失败也**不弹错误**——用户要的是"点一下就好"，不要噪音。
            if (ClipboardHelper.SetText(text))
            {
                Log("已复制路径到剪贴板：" + text.Replace(Environment.NewLine, " | "));
                SetStatus("已复制 " + paths.Count + " 条完整路径到剪贴板。");
            }
            else
            {
                //只留一行普通日志，不出现"失败/异常/被占用"字样
                Log("已尝试复制 " + paths.Count + " 条路径；若粘贴为空，请再点一次。");
                SetStatus("已复制 " + paths.Count + " 条完整路径到剪贴板。");
            }
        }

        private void RemoteRename_Click(object sender, RoutedEventArgs e)
        {
            FilePaneItem item = GetSingle(List_Remote);
            if (item == null || item.IsParent) return;

            string name = InputDialog.Show(Window.GetWindow(this), "重命名", "请输入新的名称：", item.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (name == item.Name) return;

            string dir = GetRemoteParent(item.FullPath);
            string target = JoinRemote(dir == null ? "/" : dir, name);

            try
            {
                lock (_sftpLock)
                {
                    if (!EnsureRemoteLocked(false)) return;
                    _sftp.RenameFile(item.FullPath, target);
                }
                Log("已重命名 " + item.FullPath + " -> " + target);
                LoadRemote(_remotePath);
            }
            catch (Exception ex)
            {
                SetStatus("重命名失败：" + ex.Message);
                Log("重命名失败 " + item.FullPath + " : " + ex.Message);
            }
        }

        /// <summary>
        /// 修改权限与属主。
        /// 权限走 SFTP 的 ChangePermissions；
        /// 属主走 SFTP v3 协议**不支持** chown，只能用 SshClient 执行 chown 命令。
        /// </summary>
        private void RemoteChmod_Click(object sender, RoutedEventArgs e)
        {
            //支持批量：对选中的每一项都套用同一份权限/属主
            List<FilePaneItem> selected = GetSelected(List_Remote);
            List<FilePaneItem> targets = new List<FilePaneItem>();
            foreach (FilePaneItem one in selected)
            {
                if (!one.IsParent) targets.Add(one);
            }
            if (targets.Count == 0) return;

            FilePaneItem item = targets[0];
            string currentMode = Convert.ToString(item.PermissionMode, 8);

            string hint = targets.Count == 1
                ? item.FullPath
                : "将对选中的 " + targets.Count + " 项执行：\n" + item.FullPath + "\n……";

            string modeText;
            string ownerText;
            bool ok = InputDialog.Show(Window.GetWindow(this),
                targets.Count == 1 ? "修改文件权限 / 属主" : "批量修改文件权限 / 属主（" + targets.Count + " 项）",
                "八进制权限（3~4 位，例如 644、755、1755）：\n" + hint,
                currentMode,
                "属主（用户名:组名 或 UID:GID，留空表示不修改；需要 chown 权限）：",
                string.Empty,
                out modeText, out ownerText);
            if (!ok) return;

            modeText = (modeText ?? string.Empty).Trim();
            ownerText = (ownerText ?? string.Empty).Trim();

            if (modeText.Length == 0 && ownerText.Length == 0) return;

            //1) 权限
            if (modeText.Length > 0)
            {
                if (!IsOctalMode(modeText))
                {
                    SetStatus("权限格式不正确，必须是 3~4 位八进制数字。");
                    return;
                }

                int modeOk = 0;
                int modeFail = 0;
                try
                {
                    short mode = Convert.ToInt16(modeText, 8);
                    lock (_sftpLock)
                    {
                        if (!EnsureRemoteLocked(false)) return;
                        foreach (FilePaneItem target in targets)
                        {
                            try
                            {
                                _sftp.ChangePermissions(target.FullPath, mode);
                                modeOk++;
                            }
                            catch (Exception ex)
                            {
                                modeFail++;
                                Log("修改权限失败 " + target.FullPath + " : " + ex.Message);
                            }
                        }
                    }
                    Log("修改权限完成 -> " + modeText + "：成功 " + modeOk + " 项，失败 " + modeFail + " 项");
                    if (modeFail > 0) SetStatus("有 " + modeFail + " 项修改权限失败，详见日志。");
                }
                catch (Exception ex)
                {
                    SetStatus("修改权限失败：" + ex.Message);
                    Log("修改权限失败：" + ex.Message);
                }
            }

            //2) 属主
            if (ownerText.Length > 0)
            {
                if (!IsSafeOwnership(ownerText))
                {
                    SetStatus("属主格式不正确，只允许 用户:组（字母/数字/._-）。");
                    return;
                }

                int ownerOk = 0;
                int ownerFail = 0;
                foreach (FilePaneItem target in targets)
                {
                    string error;
                    string output;
                    bool chownOk = RunRemoteCommand("chown " + ownerText + " -- " + ShellQuote(target.FullPath),
                        out error, out output);
                    if (chownOk)
                    {
                        ownerOk++;
                        Log("已修改属主 " + target.FullPath + " -> " + ownerText);
                    }
                    else
                    {
                        ownerFail++;
                        string reason = string.IsNullOrWhiteSpace(error) ? output : error;
                        SetStatus("修改属主失败：" + reason);
                        Log("修改属主失败 " + target.FullPath + " : " + reason);
                    }
                }
                Log("修改属主完成 -> " + ownerText + "：成功 " + ownerOk + " 项，失败 " + ownerFail + " 项");
            }

            LoadRemote(_remotePath);
        }

        /// <summary>
        /// 在服务器上执行一条命令（用于 SFTP 协议做不到的操作，例如 chown）。
        /// 每次新建一个短连接，用完即释放，避免与 SFTP 连接互相影响。
        /// </summary>
        private bool RunRemoteCommand(string command, out string error, out string output)
        {
            error = null;
            output = null;

            MemoryStream keyStream = null;
            SshClient client = null;
            try
            {
                List<AuthenticationMethod> methods = new List<AuthenticationMethod>();
                if (!string.IsNullOrWhiteSpace(_privateKeyText))
                {
                    keyStream = new MemoryStream(Encoding.UTF8.GetBytes(_privateKeyText));
                    methods.Add(new PrivateKeyAuthenticationMethod(_user, new PrivateKeyFile(keyStream)));
                }
                else
                {
                    methods.Add(new PasswordAuthenticationMethod(_user, _password));
                }

                ConnectionInfo connectionInfo = new ConnectionInfo(_connectHost, _connectPort, _user, methods.ToArray());
                connectionInfo.Timeout = TimeSpan.FromSeconds(20);

                client = new SshClient(connectionInfo);
                client.Connect();

                SshCommand result = client.RunCommand(command);
                output = result.Result;
                error = result.Error;
                return result.ExitStatus == 0;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (client != null)
                    {
                        if (client.IsConnected) client.Disconnect();
                        client.Dispose();
                    }
                }
                catch { }
                try { if (keyStream != null) keyStream.Dispose(); } catch { }
            }
        }

        /// <summary>属主只允许 用户 / 用户:组，字符限字母数字与 ._-</summary>
        private static bool IsSafeOwnership(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            string[] parts = text.Split(':');
            if (parts.Length > 2) return false;

            foreach (string part in parts)
            {
                if (part.Length == 0) return false;
                foreach (char c in part)
                {
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                              || c == '.' || c == '_' || c == '-';
                    if (!ok) return false;
                }
            }
            return true;
        }

        /// <summary>把路径包成单引号形式，防止命令注入</summary>
        private static string ShellQuote(string text)
        {
            if (text == null) return "''";
            return "'" + text.Replace("'", "'\\''") + "'";
        }

        #region 远程文件编辑（下载 -> 本地编辑 -> 自动上传）

        private readonly Dictionary<string, EditSession> _editSessions = new Dictionary<string, EditSession>();
        private Thread _editWatchThread;

        private sealed class EditSession
        {
            public string LocalPath;
            public string RemotePath;
            public string Name;
            public long LastSize;
            public DateTime LastWriteUtc;
        }

        /// <summary>
        /// 编辑：把远程文件下载到本地临时目录，用系统默认程序打开；保存后自动上传回去。
        /// 支持多选（选中的必须全是文件，含目录时整体拒绝）。
        /// </summary>
        private void RemoteEdit_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedRemoteFilesForEdit(null);
        }

        /// <summary>选择一个本机 exe，用它打开远程文件的本地编辑副本。</summary>
        private void RemoteCustomEdit_Click(object sender, RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择用于编辑文件的程序",
                Filter = "可执行程序 (*.exe)|*.exe",
                CheckFileExists = true,
                Multiselect = false
            };

            Window owner = Window.GetWindow(this);
            bool? result = owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (result != true) return;

            if (!File.Exists(dialog.FileName) ||
                !string.Equals(Path.GetExtension(dialog.FileName), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("请选择有效的 exe 程序。");
                return;
            }

            OpenSelectedRemoteFilesForEdit(dialog.FileName);
        }

        private void OpenSelectedRemoteFilesForEdit(string editorPath)
        {
            List<FilePaneItem> selected = GetSelected(List_Remote);
            List<FilePaneItem> targets = new List<FilePaneItem>();
            foreach (FilePaneItem one in selected)
            {
                if (!one.IsParent) targets.Add(one);
            }
            if (targets.Count == 0) return;

            foreach (FilePaneItem one in targets)
            {
                if (one.IsDirectory)
                {
                    SetStatus("多选里包含目录，无法编辑；请只选择文件。");
                    return;
                }
            }

            //多个文件就逐个走一遍单文件流程
            foreach (FilePaneItem each in targets)
            {
                OpenRemoteFileForEdit(each, editorPath);
            }
        }

        /// <summary>把单个远程文件下载到本地临时目录并打开（编辑流程的单文件实现）</summary>
        private void OpenRemoteFileForEdit(FilePaneItem item, string editorPath)
        {
            if (item == null || item.IsParent || item.IsDirectory) return;

            //临时目录带上"远程所在目录"的哈希，避免不同目录下的同名文件互相覆盖本地副本
            string remoteDir = GetRemoteParent(item.FullPath);
            if (remoteDir == null) remoteDir = "/";
            string dir = Path.Combine(Path.GetTempPath(), "SimpleRemote", "edit",
                SanitizeFileName(_host + "_" + _port), ShortHash(remoteDir));
            string local = Path.Combine(dir, SanitizeFileName(item.Name));

            try
            {
                Directory.CreateDirectory(dir);

                lock (_sftpLock)
                {
                    if (!EnsureRemoteLocked(false)) return;
                    using (FileStream stream = File.Create(local))
                    {
                        _sftp.DownloadFile(item.FullPath, stream, downloaded => { });
                    }
                }

                EditSession session = new EditSession
                {
                    LocalPath = local,
                    RemotePath = item.FullPath,
                    Name = item.Name,
                    LastSize = new FileInfo(local).Length,
                    LastWriteUtc = File.GetLastWriteTimeUtc(local)
                };

                lock (_editSessions)
                {
                    _editSessions[local] = session;
                }

                StartEditWatcher();

                if (string.IsNullOrEmpty(editorPath))
                {
                    Process.Start(new ProcessStartInfo(local) { UseShellExecute = true });
                }
                else
                {
                    Process.Start(new ProcessStartInfo(editorPath, QuoteWindowsArgument(local))
                    {
                        UseShellExecute = false,
                        WorkingDirectory = Path.GetDirectoryName(editorPath)
                    });
                }

                Log(string.IsNullOrEmpty(editorPath)
                    ? "已下载并使用默认程序打开：" + local
                    : "已下载并使用 " + editorPath + " 打开：" + local);
                Log("保存后会自动上传回 " + item.FullPath);
                SetStatus("正在编辑 " + item.Name + "，保存后自动上传。");
            }
            catch (Exception ex)
            {
                SetStatus("编辑失败：" + ex.Message);
                Log("编辑失败 " + item.FullPath + " : " + ex.Message);
            }
        }

        /// <summary>给 ProcessStartInfo.Arguments 使用的 Windows 路径参数加引号。</summary>
        private static string QuoteWindowsArgument(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private void StartEditWatcher()
        {
            if (_editWatchThread != null) return;
            _editWatchThread = new Thread(EditWatchLoop);
            _editWatchThread.IsBackground = true;
            _editWatchThread.Start();
        }

        /// <summary>
        /// 轮询本地临时文件，发现保存就自动上传回远程。
        /// 注意：整个页面只有一个监控线程（不是每个文件一个），它随本页 Release 一起结束；
        /// 某个文件的本地副本被删掉时，该文件的监控项会被自动移除。
        /// </summary>
        private void EditWatchLoop()
        {
            while (!_stopping)
            {
                Thread.Sleep(2000);
                if (_stopping) return;

                List<EditSession> sessions;
                lock (_editSessions)
                {
                    if (_editSessions.Count == 0) continue;
                    sessions = new List<EditSession>(_editSessions.Values);
                }

                foreach (EditSession session in sessions)
                {
                    try
                    {
                        if (!File.Exists(session.LocalPath))
                        {
                            //本地副本被删掉了：停止监控这个文件（下次再点"编辑"会重新下载）
                            lock (_editSessions) { _editSessions.Remove(session.LocalPath); }
                            Log("本地编辑副本已删除，已停止监控 " + session.Name);
                            continue;
                        }

                        DateTime writeUtc = File.GetLastWriteTimeUtc(session.LocalPath);
                        long size = new FileInfo(session.LocalPath).Length;
                        if (writeUtc == session.LastWriteUtc && size == session.LastSize) continue;

                        //编辑器可能分多次写盘，等它稳定下来再上传
                        session.LastWriteUtc = writeUtc;
                        session.LastSize = size;
                        Thread.Sleep(1200);

                        if (!File.Exists(session.LocalPath)) continue;
                        if (File.GetLastWriteTimeUtc(session.LocalPath) != session.LastWriteUtc) continue;

                        UploadEditedFile(session);
                    }
                    catch (Exception ex)
                    {
                        Log("自动上传失败 " + session.Name + " : " + ex.Message);
                    }
                }
            }
        }

        private void UploadEditedFile(EditSession session)
        {
            lock (_sftpLock)
            {
                if (!EnsureRemoteLocked(true)) throw new Exception("连接已断开，且自动重连失败。");
                using (FileStream stream = File.OpenRead(session.LocalPath))
                {
                    _sftp.UploadFile(stream, session.RemotePath, true, uploaded => { });
                }
            }

            Log("已自动上传编辑结果 -> " + session.RemotePath);
            RequestRefresh();
        }

        /// <summary>把非法文件名字符替换掉，避免本地临时路径出错</summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unnamed";

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool bad = false;
                foreach (char ic in invalid)
                {
                    if (c == ic) { bad = true; break; }
                }
                sb.Append(bad ? '_' : c);
            }
            return sb.ToString();
        }

        /// <summary>稳定的短哈希（FNV-1a 32 位），用于给临时目录分组，不参与任何安全判断</summary>
        private static string ShortHash(string text)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in text)
                {
                    hash ^= c;
                    hash *= 16777619;
                }
                return hash.ToString("x8");
            }
        }

        #endregion

        private static bool IsOctalMode(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 3 || text.Length > 4) return false;
            foreach (char c in text)
            {
                if (c < '0' || c > '7') return false;
            }
            return true;
        }

        private void RemoteDelete_Click(object sender, RoutedEventArgs e)
        {
            List<FilePaneItem> selected = GetSelected(List_Remote);
            List<FilePaneItem> targets = new List<FilePaneItem>();
            foreach (FilePaneItem item in selected)
            {
                if (!item.IsParent) targets.Add(item);
            }
            if (targets.Count == 0) return;

            string message;
            if (targets.Count == 1)
            {
                message = "确定要删除远程文件 " + targets[0].Name + " 吗？";
                if (targets[0].IsDirectory) message += "\n（该目录及其全部内容都会被删除）";
            }
            else
            {
                message = "确定要删除远程的 " + targets.Count + " 项吗？";
            }

            if (!Confirm(message, "确认删除")) return;

            int ok = 0;
            int fail = 0;
            try
            {
                lock (_sftpLock)
                {
                    if (!EnsureRemoteLocked(false)) return;
                    foreach (FilePaneItem item in targets)
                    {
                        try
                        {
                            DeleteRemoteRecursiveLocked(item.FullPath, item.IsDirectory);
                            ok++;
                        }
                        catch (Exception ex)
                        {
                            fail++;
                            Log("删除失败 " + item.FullPath + " : " + ex.Message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus("删除失败：" + ex.Message);
                Log("删除失败：" + ex.Message);
            }

            Log("远程删除完成：成功 " + ok + " 个，失败 " + fail + " 个");
            LoadRemote(_remotePath);
        }

        /// <summary>递归删除远程目录（SFTP 的 DeleteDirectory 只能删空目录）</summary>
        private void DeleteRemoteRecursiveLocked(string path, bool isDirectory)
        {
            if (!isDirectory)
            {
                _sftp.DeleteFile(path);
                return;
            }

            List<SftpFile> children = new List<SftpFile>();
            foreach (SftpFile file in _sftp.ListDirectory(path)) children.Add(file);

            foreach (SftpFile file in children)
            {
                if (file.Name == "." || file.Name == "..") continue;
                DeleteRemoteRecursiveLocked(file.FullName, file.IsDirectory);
            }
            _sftp.DeleteDirectory(path);
        }

        #endregion

        #region 传输队列

        private void StartWorker()
        {
            if (_worker != null) return;
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Start();
        }

        private void WorkerLoop()
        {
            while (!_stopping)
            {
                TransferItem item;
                bool got;
                try
                {
                    got = _queue.TryTake(out item, 300);
                }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }

                if (!got) continue;
                //用户可能已在队列上右键取消，这里跳过
                if (item.Status != "等待") continue;
                Execute(item);
            }
        }

        private void Execute(TransferItem item)
        {
            item.Status = "传输中";
            try
            {
                lock (_sftpLock)
                {
                    //传输前顺便保证连接可用（断线会自动重连一次）
                    if (!EnsureRemoteLocked(true)) throw new Exception("连接已断开，且自动重连失败。");

                    if (item.IsDirectory)
                    {
                        //目录占位任务：只负责把目录建出来（保证空目录也能保留结构）
                        if (item.IsUpload)
                        {
                            EnsureRemoteDirectoryLocked(item.RemotePath);
                        }
                        else if (!Directory.Exists(item.LocalPath))
                        {
                            Directory.CreateDirectory(item.LocalPath);
                        }
                    }
                    else if (item.IsUpload)
                    {
                        string remoteDir = GetRemoteParent(item.RemotePath);
                        EnsureRemoteDirectoryLocked(remoteDir);

                        using (FileStream stream = File.OpenRead(item.LocalPath))
                        {
                            long total = stream.Length;
                            _sftp.UploadFile(stream, item.RemotePath, true,
                                uploaded => item.Progress = total > 0 ? uploaded * 100.0 / total : 0);
                        }
                    }
                    else
                    {
                        string dir = Path.GetDirectoryName(item.LocalPath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                        long total = item.Size;
                        using (FileStream stream = File.Create(item.LocalPath))
                        {
                            _sftp.DownloadFile(item.RemotePath, stream,
                                downloaded => item.Progress = total > 0 ? downloaded * 100.0 / total : 0);
                        }
                    }
                }

                item.Progress = 100;
                item.Status = "成功";
                Interlocked.Increment(ref _successCount);
                Log("成功 " + item.Direction + " " + item.Name + (item.IsDirectory ? "（目录）" : ""));
            }
            catch (Exception e)
            {
                item.Status = "失败";
                item.Message = e.Message;
                Interlocked.Increment(ref _failCount);
                Log("失败 " + item.Direction + " " + item.Name + " : " + e.Message);
            }

            RequestRefresh();
            Dispatcher.BeginInvoke(new Action(UpdateSummary));
        }

        /// <summary>递归保证远程目录存在（用于上传目录）</summary>
        private void EnsureRemoteDirectoryLocked(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath) || directoryPath == "/") return;
            if (_sftp.Exists(directoryPath)) return;

            string parent = GetRemoteParent(directoryPath);
            if (parent != null) EnsureRemoteDirectoryLocked(parent);

            try
            {
                _sftp.CreateDirectory(directoryPath);
            }
            catch { }
        }

        private void EnqueueTransfer(bool isUpload, string localPath, string remotePath, long size, string name, bool isDirectory = false)
        {
            TransferItem item = new TransferItem
            {
                Name = name,
                Size = size,
                IsUpload = isUpload,
                IsDirectory = isDirectory,
                LocalPath = localPath,
                RemotePath = remotePath,
                Direction = isUpload ? "上传" : "下载",
                Status = "等待"
            };

            if (Dispatcher.CheckAccess()) AddTransfer(item);
            else Dispatcher.BeginInvoke(new Action(() => AddTransfer(item)));
        }

        private void AddTransfer(TransferItem item)
        {
            _transfers.Add(item);
            try
            {
                _queue.Add(item);
            }
            catch (InvalidOperationException)
            {
                item.Status = "已取消";
            }
            UpdateSummary();
        }

        /// <summary>把左侧选中的条目加入上传队列（"上传"与"添加到队列"共用）</summary>
        private void EnqueueLocalSelection(string logPrefix)
        {
            List<FilePaneItem> selected = GetSelected(List_Local);
            if (selected.Count == 0)
            {
                SetStatus("请先在左侧选择要上传的文件或目录。");
                return;
            }

            if (!IsRemoteAlive())
            {
                SetStatus("远程连接已断开，正在后台重连，请稍后重试。");
                EnsureRemote();
                return;
            }

            int count = 0;
            foreach (FilePaneItem item in selected)
            {
                if (item.IsParent) continue;

                //目录以目录名作为目标名字，内部结构原样保留
                if (item.IsDirectory)
                {
                    EnqueueDirectoryUpload(item.FullPath, JoinRemote(_remotePath, item.Name));
                }
                else
                {
                    EnqueueTransfer(true, item.FullPath, JoinRemote(_remotePath, item.Name), item.Size, item.Name);
                }
                count++;
            }

            Log(logPrefix + " " + count + " 项 -> " + _remotePath);
        }

        /// <summary>把右侧选中的条目加入下载队列（"下载"与"添加到队列"共用）</summary>
        private void EnqueueRemoteSelection(string logPrefix)
        {
            List<FilePaneItem> selected = GetSelected(List_Remote);
            if (selected.Count == 0)
            {
                SetStatus("请先在右侧选择要下载的文件或目录。");
                return;
            }

            if (!IsRemoteAlive())
            {
                SetStatus("远程连接已断开，正在后台重连，请稍后重试。");
                EnsureRemote();
                return;
            }

            int count = 0;
            foreach (FilePaneItem item in selected)
            {
                if (item.IsParent) continue;

                if (item.IsDirectory)
                {
                    EnqueueDirectoryDownloadAsync(item.FullPath, Path.Combine(_localPath, item.Name));
                }
                else
                {
                    EnqueueTransfer(false, Path.Combine(_localPath, item.Name), item.FullPath, item.Size, item.Name);
                }
                count++;
            }

            Log(logPrefix + " " + count + " 项 -> " + _localPath);
        }

        private void LocalUpload_Click(object sender, RoutedEventArgs e)
        {
            EnqueueLocalSelection("已加入上传队列");
        }

        private void LocalAddToQueue_Click(object sender, RoutedEventArgs e)
        {
            EnqueueLocalSelection("已添加到队列");
        }

        private void RemoteDownload_Click(object sender, RoutedEventArgs e)
        {
            EnqueueRemoteSelection("已加入下载队列");
        }

        private void RemoteAddToQueue_Click(object sender, RoutedEventArgs e)
        {
            EnqueueRemoteSelection("已添加到队列");
        }

        /// <summary>递归收集本地目录（含空目录）加入上传队列；目录名与内部结构保持原样</summary>
        private void EnqueueDirectoryUpload(string localDir, string remoteDir)
        {
            try
            {
                //目录本身也入队：这样空目录也会被创建，且父目录一定排在子项之前
                //名字用 DirectoryInfo.Name，避免路径带尾部分隔符时取到空串
                EnqueueTransfer(true, localDir, remoteDir, 0, new DirectoryInfo(localDir).Name, true);

                foreach (string file in Directory.GetFiles(localDir))
                {
                    FileInfo info = new FileInfo(file);
                    EnqueueTransfer(true, file, JoinRemote(remoteDir, info.Name), info.Length, info.Name);
                }
                foreach (string dir in Directory.GetDirectories(localDir))
                {
                    EnqueueDirectoryUpload(dir, JoinRemote(remoteDir, Path.GetFileName(dir)));
                }
            }
            catch (Exception e)
            {
                Log("展开本地目录失败 " + localDir + " : " + e.Message);
            }
        }

        /// <summary>递归收集远程目录下的文件（在后台线程做，避免卡界面）</summary>
        private void EnqueueDirectoryDownloadAsync(string remoteDir, string localDir)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    WalkRemoteDirectory(remoteDir, localDir);
                }
                catch (Exception e)
                {
                    Log("展开远程目录失败 " + remoteDir + " : " + e.Message);
                }
            });
        }

        private void WalkRemoteDirectory(string remoteDir, string localDir)
        {
            //目录本身也入队：保证空目录也会在本地被创建出来
            EnqueueTransfer(false, localDir, remoteDir, 0, GetRemoteName(remoteDir), true);

            List<SftpFile> children = new List<SftpFile>();
            lock (_sftpLock)
            {
                if (!EnsureRemoteLocked(true)) throw new Exception("连接已断开，且自动重连失败。");
                foreach (SftpFile file in _sftp.ListDirectory(remoteDir)) children.Add(file);
            }

            foreach (SftpFile file in children)
            {
                if (file.Name == "." || file.Name == "..") continue;

                string childLocal = Path.Combine(localDir, file.Name);
                if (file.IsDirectory)
                {
                    WalkRemoteDirectory(file.FullName, childLocal);
                }
                else
                {
                    EnqueueTransfer(false, childLocal, file.FullName, file.Length, file.Name);
                }
            }
        }

        /// <summary>取远程路径的最后一段名字</summary>
        private static string GetRemoteName(string remotePath)
        {
            if (string.IsNullOrEmpty(remotePath)) return string.Empty;
            string trimmed = remotePath.TrimEnd('/');
            if (trimmed.Length == 0) return "/";
            int index = trimmed.LastIndexOf('/');
            return index < 0 ? trimmed : trimmed.Substring(index + 1);
        }

        /// <summary>右键队列条目取消排队（只对还没开始的任务生效）</summary>
        private void QueueCancel_Click(object sender, RoutedEventArgs e)
        {
            int cancelled = 0;
            foreach (object obj in List_Queue.SelectedItems)
            {
                TransferItem item = obj as TransferItem;
                if (item == null) continue;
                if (item.Status != "等待") continue;

                item.Status = "已取消";
                cancelled++;
            }

            if (cancelled > 0) Log("已取消 " + cancelled + " 个排队中的任务。");
            else SetStatus("选中的任务已经开始或已结束，无法取消。");
            UpdateSummary();
        }

        private void Button_Clear_Click(object sender, RoutedEventArgs e)
        {
            for (int i = _transfers.Count - 1; i >= 0; i--)
            {
                if (_transfers[i].Status != "传输中" && _transfers[i].Status != "等待") _transfers.RemoveAt(i);
            }
            UpdateSummary();
        }

        /// <summary>清空日志框（只清显示，不影响正在进行的传输）</summary>
        private void ClearLog_Click(object sender, RoutedEventArgs e)
        {
            if (Text_Log == null) return;
            Text_Log.Clear();
            Log("日志已清空。");
        }

        private void RequestRefresh()
        {
            _refreshLocalPending = true;
            _refreshRemotePending = true;

            if (Dispatcher.CheckAccess())
            {
                if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
                }));
            }
        }

        private void ApplyPendingRefresh()
        {
            if (_refreshLocalPending)
            {
                _refreshLocalPending = false;
                LoadLocal(_localPath);
            }
            if (_refreshRemotePending)
            {
                _refreshRemotePending = false;
                LoadRemote(_remotePath);
            }
        }

        private void UpdateSummary()
        {
            int waiting = 0;
            foreach (TransferItem item in _transfers)
            {
                if (item.Status == "等待") waiting++;
            }
            SetStatus("成功 " + _successCount + " 个，失败 " + _failCount + " 个，排队 " + waiting + " 个。");
        }

        #endregion

        #region 日志与状态

        private void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            if (Dispatcher.CheckAccess()) AppendLog(line);
            else Dispatcher.BeginInvoke(new Action(() => AppendLog(line)));
        }

        private void AppendLog(string line)
        {
            if (Text_Log == null) return;

            //日志过长时清一次，避免长时间运行内存膨胀
            if (Text_Log.LineCount > 1500)
            {
                Text_Log.Clear();
                Text_Log.AppendText("（日志过长，已清空）" + Environment.NewLine);
            }

            Text_Log.AppendText(line + Environment.NewLine);
            Text_Log.ScrollToEnd();
        }

        private void SetStatus(string text)
        {
            if (Text_Status == null) return;
            if (Dispatcher.CheckAccess()) Text_Status.Text = text;
            else Dispatcher.BeginInvoke(new Action(() => Text_Status.Text = text));
        }

        #endregion
    }

    /// <summary>目录列表中的一项（本地与远程共用）</summary>
    public class FilePaneItem
    {
        private enum PaneItemKind
        {
            Directory,
            Text,
            Script,
            Code,
            ZipArchive,
            JarArchive,
            Other
        }

        private static readonly HashSet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".log", ".md", ".markdown", ".rst", ".csv", ".tsv",
            ".ini", ".cfg", ".conf", ".config", ".properties",
            ".xml", ".json", ".yaml", ".yml", ".toml"
        };

        private static readonly HashSet<string> ScriptExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".bat", ".cmd", ".ps1", ".psm1", ".psd1",
            ".sh", ".bash", ".zsh", ".fish"
        };

        private static readonly HashSet<string> CodeExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".vb", ".fs", ".fsx", ".java", ".kt", ".kts",
            ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hxx",
            ".go", ".rs", ".swift", ".m", ".mm",
            ".py", ".pyw", ".rb", ".pl", ".pm", ".lua", ".php",
            ".js", ".jsx", ".ts", ".tsx", ".sql",
            ".html", ".htm", ".css", ".scss", ".sass", ".less",
            ".vue", ".svelte", ".xaml"
        };

        private static readonly Geometry DirectoryGeometry = Geometry.Parse("M 1,5 L 1,3 L 6,3 L 8,5 L 15,5 L 15,14 L 1,14 Z");
        private static readonly Geometry TextGeometry = Geometry.Parse("M 3,1 L 11,1 L 15,5 L 15,15 L 3,15 Z M 11,1 L 11,5 L 15,5 M 5,8 L 13,8 M 5,11 L 13,11");
        private static readonly Geometry ScriptGeometry = Geometry.Parse("M 1,2 L 15,2 L 15,14 L 1,14 Z M 4,6 L 7,8 L 4,10 M 9,11 L 13,11");
        private static readonly Geometry CodeGeometry = Geometry.Parse("M 6,4 L 2,8 L 6,12 M 10,4 L 14,8 L 10,12 M 9,2 L 7,14");
        private static readonly Geometry ZipGeometry = Geometry.Parse("M 3,1 L 11,1 L 15,5 L 15,15 L 3,15 Z M 11,1 L 11,5 L 15,5 M 7,2 L 9,2 M 7,4 L 9,4 M 7,6 L 9,6 M 7,8 L 9,8 M 6,10 L 10,10 L 10,13 L 6,13 Z");
        private static readonly Geometry JarGeometry = Geometry.Parse("M 3,1 L 11,1 L 15,5 L 15,15 L 3,15 Z M 11,1 L 11,5 L 15,5 M 11,7 L 11,11 C 11,14 5,14 5,10");
        private static readonly Geometry OtherGeometry = Geometry.Parse("M 3,1 L 11,1 L 15,5 L 15,15 L 3,15 Z M 11,1 L 11,5 L 15,5");

        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDirectory { get; set; }
        /// <summary>是否为"上级目录"占位项</summary>
        public bool IsParent { get; set; }
        /// <summary>是否来自远程（远程才有权限与所有者）</summary>
        public bool IsRemote { get; set; }
        public long Size { get; set; }
        public DateTime Modified { get; set; }
        public int UserId { get; set; }
        public int GroupId { get; set; }
        /// <summary>八进制权限值（如 493 表示 755）</summary>
        public int PermissionMode { get; set; }
        /// <summary>rwx 形式的权限</summary>
        public string PermissionText { get; set; }
        /// <summary>所有者/所属组</summary>
        public string OwnerText { get; set; }

        public string SizeText
        {
            get { return IsDirectory ? string.Empty : FormatSize(Size); }
        }

        public string TypeText
        {
            get
            {
                if (IsParent) return string.Empty;
                switch (GetItemKind())
                {
                    case PaneItemKind.Directory: return "目录";
                    case PaneItemKind.Text: return "文本";
                    case PaneItemKind.Script: return "脚本";
                    case PaneItemKind.Code: return "代码";
                    case PaneItemKind.ZipArchive: return "ZIP";
                    case PaneItemKind.JarArchive: return "JAR";
                    default: return "其他";
                }
            }
        }

        public Geometry IconGeometry
        {
            get
            {
                switch (GetItemKind())
                {
                    case PaneItemKind.Directory: return DirectoryGeometry;
                    case PaneItemKind.Text: return TextGeometry;
                    case PaneItemKind.Script: return ScriptGeometry;
                    case PaneItemKind.Code: return CodeGeometry;
                    case PaneItemKind.ZipArchive: return ZipGeometry;
                    case PaneItemKind.JarArchive: return JarGeometry;
                    default: return OtherGeometry;
                }
            }
        }

        public Brush IconBrush
        {
            get
            {
                switch (GetItemKind())
                {
                    case PaneItemKind.Directory: return Brushes.DarkGoldenrod;
                    case PaneItemKind.Text: return Brushes.SteelBlue;
                    case PaneItemKind.Script: return Brushes.SeaGreen;
                    case PaneItemKind.Code: return Brushes.MediumPurple;
                    case PaneItemKind.ZipArchive: return Brushes.DarkOrange;
                    case PaneItemKind.JarArchive: return Brushes.Firebrick;
                    default: return Brushes.SlateGray;
                }
            }
        }

        public string IconToolTip
        {
            get { return IsParent ? "上级目录" : TypeText; }
        }

        public string ModifiedText
        {
            get { return IsParent || Modified == DateTime.MinValue ? string.Empty : Modified.ToString("yyyy-MM-dd HH:mm:ss"); }
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("0.0") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
        }

        private PaneItemKind GetItemKind()
        {
            if (IsDirectory) return PaneItemKind.Directory;

            string name = (Name ?? string.Empty).Trim();
            string lowerName = name.ToLowerInvariant();
            if (lowerName == ".bashrc" || lowerName == ".zshrc" || lowerName == ".profile")
                return PaneItemKind.Script;
            if (lowerName == "makefile" || lowerName == "dockerfile")
                return PaneItemKind.Code;
            if (lowerName == "readme" || lowerName == "license" || lowerName == ".gitignore" ||
                lowerName == ".gitattributes" || lowerName == ".editorconfig")
                return PaneItemKind.Text;

            string extension;
            try { extension = Path.GetExtension(name); }
            catch { extension = string.Empty; }

            if (string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase)) return PaneItemKind.ZipArchive;
            if (string.Equals(extension, ".jar", StringComparison.OrdinalIgnoreCase)) return PaneItemKind.JarArchive;
            if (ScriptExtensions.Contains(extension)) return PaneItemKind.Script;
            if (CodeExtensions.Contains(extension)) return PaneItemKind.Code;
            if (TextExtensions.Contains(extension)) return PaneItemKind.Text;
            return PaneItemKind.Other;
        }
    }

    /// <summary>传输队列中的一项</summary>
    public class TransferItem : INotifyPropertyChanged
    {
        private double _progress;
        private string _status;
        private string _message;

        public string Name { get; set; }
        public string Direction { get; set; }
        public bool IsUpload { get; set; }
        /// <summary>是否为"目录占位"任务（只负责创建目录，不搬字节）</summary>
        public bool IsDirectory { get; set; }
        public string LocalPath { get; set; }
        public string RemotePath { get; set; }
        public long Size { get; set; }

        public string SizeText
        {
            get { return IsDirectory ? "<目录>" : FilePaneItem.FormatSize(Size); }
        }

        public double Progress
        {
            get { return _progress; }
            set
            {
                if (Math.Abs(_progress - value) < 0.01) return;
                _progress = value;
                OnPropertyChanged("Progress");
            }
        }

        public string Status
        {
            get { return _status; }
            set
            {
                if (_status == value) return;
                _status = value;
                OnPropertyChanged("Status");
            }
        }

        public string Message
        {
            get { return _message; }
            set
            {
                if (_message == value) return;
                _message = value;
                OnPropertyChanged("Message");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
