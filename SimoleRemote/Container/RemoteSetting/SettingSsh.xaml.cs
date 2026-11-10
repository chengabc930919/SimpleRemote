using SimpleRemote.Core;
using SimpleRemote.Modes;
using System.Collections.Generic;

namespace SimpleRemote.Container.RemoteSetting
{
    /// <summary>
    /// RdpPage.xaml 的交互逻辑
    /// </summary>
    public partial class SettingSsh : SettingControl
    {
        /// <summary>"~" 是特殊项：表示登录用户的家目录，连上服务器后才解析成真实路径</summary>
        public const string HomeDirToken = "~";

        private string _remoteName;
        /// <summary>当前正在编辑的连接（默认目录存在连接上，不在设置里）</summary>
        private DbItemRemoteLink _itemRemoteLink;
        /// <summary>正在灌数据，避免控件事件把值又写回去</summary>
        private bool _loading;

        /// <summary>下拉框里的一项：Id 为 null 表示"跟随全局默认"</summary>
        private sealed class ProxyChoice
        {
            public string Id;
            public string Text;
            public override string ToString() { return Text; }
        }

        public SettingSsh()
        {
            InitializeComponent();
            DataContext = null;
            AddUtilityButton(PART_Main, 3, 2, 1, 1);
            base.ResetButton_Click += ResetButton_Click;
            base.DefaultButton_Click += DefaultButton_Click;
        }

        private new void DefaultButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            UpdateDefault();
            MainWindow.ShowNoticeDialog("信息", $"已将 \"{_remoteName}\" 作为SSH的默认设置。");
        }

        private new void ResetButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            ItemSetting.Reset();
            UpdataData();
            MainWindow.ShowNoticeDialog("信息", $"\"{_remoteName}\" 远程桌面设置已重置。");
        }

        public override void Loaded(DbItemRemoteLink itemRemoteLink)
        {
            _itemRemoteLink = itemRemoteLink;
            _loading = true;

            Text_LocalDir.Text = itemRemoteLink.FileTransferLocalDir ?? string.Empty;
            Text_RemoteDir.Text = itemRemoteLink.FileTransferRemoteDir ?? string.Empty;
            Button_PickRemoteDir.Visibility = System.Windows.Visibility.Visible;


            //常用远程目录：默认给一个"家目录"占位项
            if (itemRemoteLink.RemoteDirs == null) itemRemoteLink.RemoteDirs = new List<string>();
            if (itemRemoteLink.RemoteDirs.Count == 0)
            {
                itemRemoteLink.RemoteDirs.Add(HomeDirToken);
                DatabaseServices.Update(itemRemoteLink.Id, itemRemoteLink);
            }
            RefreshRemoteDirList();

            //代理
            Check_UseProxy.IsChecked = itemRemoteLink.UseProxy;
            RefreshProxyCombo();
            ComboBox_Proxy.IsEnabled = itemRemoteLink.UseProxy;

            _loading = false;

            var itemRdpSetting = DatabaseServices.GetRemoteSetting(itemRemoteLink) as DbItemSettingSsh;
            if (itemRdpSetting != null)
            {
                _remoteName = itemRemoteLink.Name;
                DataContext = itemRdpSetting;
                ItemSetting = itemRdpSetting;
                itemRdpSetting.PropertyChanged += PropertyChanged;
                PART_Putty.Loaded(itemRemoteLink);
            }
        }

        #region 默认目录

        /// <summary>把默认目录写回连接对象并持久化</summary>
        private void SaveDefaultDirs()
        {
            if (_itemRemoteLink == null || _loading) return;
            string local = Text_LocalDir.Text;
            string remote = Text_RemoteDir.Text;
            _itemRemoteLink.FileTransferLocalDir = string.IsNullOrWhiteSpace(local) ? null : local.Trim();
            _itemRemoteLink.FileTransferRemoteDir = string.IsNullOrWhiteSpace(remote) ? null : remote.Trim();
            DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
        }

        private void Text_Dir_LostFocus(object sender, System.Windows.RoutedEventArgs e)
        {
            SaveDefaultDirs();
        }

        /// <summary>本地默认目录用文件夹选择框挑</summary>
        private void Button_PickLocalDir_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择文件上传下载的本地默认目录";
                dialog.ShowNewFolderButton = true;
                string current = Text_LocalDir.Text;
                if (!string.IsNullOrWhiteSpace(current) && System.IO.Directory.Exists(current))
                {
                    dialog.SelectedPath = current;
                }
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    Text_LocalDir.Text = dialog.SelectedPath;
                    SaveDefaultDirs();
                }
            }
        }

        /// <summary>远程目录无法离线浏览，这里只提供清空（改回家目录）</summary>
        private void Button_PickRemoteDir_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            Text_RemoteDir.Text = string.Empty;
            SaveDefaultDirs();
        }

        #endregion

        #region 常用远程目录

        private void RefreshRemoteDirList()
        {
            List_RemoteDirs.ItemsSource = null;
            List_RemoteDirs.ItemsSource = _itemRemoteLink == null ? null : _itemRemoteLink.RemoteDirs;
        }

        private void Button_AddRemoteDir_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (_itemRemoteLink == null) return;

            string input = InputDialog.Show(System.Windows.Window.GetWindow(this),
                "添加常用远程目录",
                "请输入远程目录的绝对路径（填 ~ 表示登录用户的家目录）：",
                "/");
            if (string.IsNullOrWhiteSpace(input)) return;

            input = input.Trim();
            if (!input.StartsWith("/") && input != HomeDirToken)
            {
                MainWindow.ShowNoticeDialog("提示", "远程目录必须是以 / 开头的绝对路径，或者填 ~ 表示家目录。");
                return;
            }
            if (input.Length > 1) input = input.TrimEnd('/');
            if (string.IsNullOrEmpty(input)) input = "/";

            foreach (string exist in _itemRemoteLink.RemoteDirs)
            {
                if (string.Equals(exist, input, System.StringComparison.Ordinal)) return;
            }

            _itemRemoteLink.RemoteDirs.Add(input);
            DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
            RefreshRemoteDirList();
        }

        private void Button_RemoveRemoteDir_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (_itemRemoteLink == null) return;

            string selected = List_RemoteDirs.SelectedItem as string;
            if (string.IsNullOrEmpty(selected))
            {
                MainWindow.ShowNoticeDialog("提示", "请先在列表中选择要删除的目录。");
                return;
            }

            _itemRemoteLink.RemoteDirs.Remove(selected);
            DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
            RefreshRemoteDirList();
        }

        #endregion

        #region 代理服务器

        private void RefreshProxyCombo()
        {
            List<ProxyChoice> choices = new List<ProxyChoice>();
            //第一项是"跟随全局默认"：不记录具体机器，永远是当前默认的那台
            choices.Add(new ProxyChoice { Id = null, Text = "（跟随全局默认代理）" });

            List<DbItemProxyServer> servers = DatabaseServices.GetProxyServers();
            foreach (DbItemProxyServer server in servers)
            {
                choices.Add(new ProxyChoice
                {
                    Id = server.Id,
                    Text = server.DisplayText + (server.IsDefault ? "  [默认]" : string.Empty)
                });
            }
            if (servers.Count == 0)
            {
                choices.Add(new ProxyChoice { Id = null, Text = "（尚未配置代理服务器，请到「设置」里添加）" });
            }

            ComboBox_Proxy.ItemsSource = choices;

            string currentId = _itemRemoteLink == null ? null : _itemRemoteLink.ProxyId;
            int index = 0;
            if (!string.IsNullOrEmpty(currentId))
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    if (choices[i].Id == currentId) { index = i; break; }
                }
            }
            //指定的代理被删掉了：自动退回"跟随默认"
            if (!string.IsNullOrEmpty(currentId) && (index == 0 || choices[index].Id == null))
            {
                _itemRemoteLink.ProxyId = null;
                DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
            }
            ComboBox_Proxy.SelectedIndex = index;
        }

        private void Check_UseProxy_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (_itemRemoteLink == null || _loading) return;

            bool useProxy = Check_UseProxy.IsChecked == true;
            if (useProxy && DatabaseServices.GetProxyServers().Count == 0)
            {
                Check_UseProxy.IsChecked = false;
                MainWindow.ShowNoticeDialog("提示", "还没有配置任何代理服务器。\n请先到「设置 → 全局代理服务器」里添加一台跳板机。");
                return;
            }

            ComboBox_Proxy.IsEnabled = useProxy;
            _itemRemoteLink.UseProxy = useProxy;
            DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
        }

        private void ComboBox_Proxy_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_itemRemoteLink == null || _loading) return;

            ProxyChoice choice = ComboBox_Proxy.SelectedItem as ProxyChoice;
            if (choice == null) return;

            _itemRemoteLink.ProxyId = choice.Id;
            DatabaseServices.Update(_itemRemoteLink.Id, _itemRemoteLink);
        }

        #endregion

        public override void UnLoaded()
        {
            if (ItemSetting != null) ItemSetting.PropertyChanged -= PropertyChanged;
        }

        private void PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            UpdataData();
        }
    }
}