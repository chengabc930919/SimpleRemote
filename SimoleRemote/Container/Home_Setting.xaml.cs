using SimpleRemote.Core;
using System.Collections.Generic;
using SimpleRemote.Modes;
using System.Windows;
using System.Windows.Controls;

namespace SimpleRemote.Container
{
    /// <summary>
    /// RdpPage.xaml 的交互逻辑
    /// </summary>
    public partial class Home_Setting : UserControl
    {
        public Home_Setting()
        {
            InitializeComponent();

            if (DatabaseServices.IsPassword(null)) PART_Psw_Old.IsEnabled = false;
            General_ComboBox_Location.SelectedIndex = (int)UserSettings.AppDataLocation;
            General_ComboBox_Location.SelectionChanged += General_ComboBox_Location_SelectionChanged;

            ReloadProxyList();
            ReloadLocalDirs();
        }

        #region 常用本地目录（全局，与服务器无关）

        /// <summary>刷新列表：数据来自全局设置（Setting_local），不跟服务器绑定</summary>
        private void ReloadLocalDirs()
        {
            List<string> dirs = DatabaseServices.GetLocalDirs();
            List_LocalDirs.ItemsSource = null;
            List_LocalDirs.ItemsSource = dirs;
        }

        /// <summary>把目录加进全局列表（去重；目录必须真实存在）</summary>
        private bool AddLocalDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;

            //用户可能从资源管理器复制了带引号的路径
            dir = dir.Trim().Trim('"').Trim();
            if (dir.Length == 0) return false;

            if (!System.IO.Directory.Exists(dir))
            {
                MainWindow.ShowNoticeDialog("提示", "目录不存在：\n" + dir);
                return false;
            }

            List<string> dirs = DatabaseServices.GetLocalDirs();
            foreach (string exist in dirs)
            {
                if (string.Equals(exist, dir, System.StringComparison.OrdinalIgnoreCase)) return false;
            }

            dirs.Add(dir);
            DatabaseServices.SaveLocalDirs(dirs);
            ReloadLocalDirs();
            return true;
        }

        /// <summary>浏览添加：文件夹对话框</summary>
        private void PART_LocalDir_Browse_Click(object sender, RoutedEventArgs e)
        {
            using (System.Windows.Forms.FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择要加入「常用本地目录」的文件夹";
                dialog.ShowNewFolderButton = true;

                string current = List_LocalDirs.SelectedItem as string;
                if (!string.IsNullOrWhiteSpace(current) && System.IO.Directory.Exists(current))
                {
                    dialog.SelectedPath = current;
                }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                AddLocalDir(dialog.SelectedPath);
            }
        }

        /// <summary>输入路径添加：手打或粘贴路径</summary>
        private void PART_LocalDir_Input_Click(object sender, RoutedEventArgs e)
        {
            string input = InputDialog.Show(Window.GetWindow(this),
                "添加常用本地目录",
                "请输入目录的完整路径（可直接粘贴）：",
                @"C:\");
            if (string.IsNullOrWhiteSpace(input)) return;
            AddLocalDir(input);
        }

        private void PART_LocalDir_Delete_Click(object sender, RoutedEventArgs e)
        {
            string selected = List_LocalDirs.SelectedItem as string;
            if (string.IsNullOrEmpty(selected))
            {
                MainWindow.ShowNoticeDialog("提示", "请先在列表中选择要删除的目录。");
                return;
            }

            List<string> dirs = DatabaseServices.GetLocalDirs();
            dirs.Remove(selected);
            DatabaseServices.SaveLocalDirs(dirs);
            ReloadLocalDirs();
        }

        #endregion

        #region 全局代理服务器（SSH 跳板机）

        private void ReloadProxyList()
        {
            List_Proxy.ItemsSource = null;
            List_Proxy.ItemsSource = DatabaseServices.GetProxyServers();
        }

        private void PART_Proxy_Add_Click(object sender, RoutedEventArgs e)
        {
            DbItemProxyServer item = new DbItemProxyServer { Port = 22 };
            //第一台顺手设为默认，省得用户还要再点一次
            if (DatabaseServices.GetProxyServers().Count == 0) item.IsDefault = true;

            if (!ProxyDialog.Show(Window.GetWindow(this), item)) return;

            DatabaseServices.SaveProxyServer(item);
            ReloadProxyList();
        }

        private void PART_Proxy_Edit_Click(object sender, RoutedEventArgs e)
        {
            DbItemProxyServer selected = List_Proxy.SelectedItem as DbItemProxyServer;
            if (selected == null)
            {
                MainWindow.ShowNoticeDialog("提示", "请先在列表中选择一台代理服务器。");
                return;
            }

            //改副本，取消时不影响原对象
            DbItemProxyServer copy = selected.Clone();
            if (!ProxyDialog.Show(Window.GetWindow(this), copy)) return;

            DatabaseServices.SaveProxyServer(copy);
            ReloadProxyList();
        }

        private void PART_Proxy_Delete_Click(object sender, RoutedEventArgs e)
        {
            DbItemProxyServer selected = List_Proxy.SelectedItem as DbItemProxyServer;
            if (selected == null)
            {
                MainWindow.ShowNoticeDialog("提示", "请先在列表中选择一台代理服务器。");
                return;
            }

            MessageBoxResult result = MessageBox.Show(Window.GetWindow(this),
                "确定要删除代理服务器「" + (string.IsNullOrEmpty(selected.Name) ? selected.EndPoint : selected.Name) + "」吗？\n" +
                "已经勾选了它的连接会自动退回到当前默认代理服务器（没有默认则变直连）。",
                "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;

            DatabaseServices.DeleteProxyServer(selected.Id);
            ReloadProxyList();
        }

        private void PART_Proxy_Default_Click(object sender, RoutedEventArgs e)
        {
            DbItemProxyServer selected = List_Proxy.SelectedItem as DbItemProxyServer;
            if (selected == null)
            {
                MainWindow.ShowNoticeDialog("提示", "请先在列表中选择一台代理服务器。");
                return;
            }

            DatabaseServices.SetDefaultProxyServer(selected.Id);
            ReloadProxyList();
        }

        private void List_Proxy_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            PART_Proxy_Edit_Click(sender, e);
        }

        #endregion

        private void CheckBox_Checked_General(object sender, RoutedEventArgs e)
        {
            //在系统托盘（通知区域）显示应用程序
            if (sender == PART_Tray)
            {
                UserSettings.NotifyIcon = PART_Tray.IsChecked.Value;
            }
            //开机自启
            if (sender == PART_Bootup)
            {
                try
                {
                    UserSettings.Bootup = PART_Bootup.IsChecked.Value;
                }
                catch
                {
                    PART_Bootup.IsChecked = false;
                    MainWindow.ShowMessageDialog("提示", "无法设置开机自启，请尝试用管理员权限运行。");
                }
            }
        }

        private void PART_Psw_Change_Click(object sender, RoutedEventArgs e)
        {
            if (PART_Psw_Old.IsEnabled && !DatabaseServices.IsPassword(PART_Psw_Old.Password))
            {
                MainWindow.ShowNoticeDialog("提示", "修改密码失败，原密码不正确。");
                return;
            }
            else if (PART_Psw_New.Password != PART_Psw_Repeat.Password)
            {
                MainWindow.ShowNoticeDialog("提示", "修改密码失败，两次输入的密码不一致。");
                return;
            }
            DatabaseServices.ChangePassword(PART_Psw_New.Password);
            MainWindow.ShowNoticeDialog("提示", "修改密码成功。");

            PART_Psw_Old.IsEnabled = !DatabaseServices.IsPassword(null);
            PART_Psw_New.Password = "";
            PART_Psw_Old.Password = "";
            PART_Psw_Repeat.Password = "";
        }

        /// <summary>
        /// 数据存储目录被改变
        /// </summary>
        private void General_ComboBox_Location_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UserSettings.NewAppDataLocation = (DataStoreLocation)General_ComboBox_Location.SelectedIndex;
        }

        /// <summary>
        /// 重置远程连接默认设置
        /// </summary>
        private void PART_Reset_Change_Click(object sender, RoutedEventArgs e)
        {
            int i = 0;
            DbItemSetting itemSetting;
            if (PART_Reset_Rdp.IsChecked.Value)
            {
                i++;
                itemSetting = DbItemSettingRdp.FromDefault();
                itemSetting.SetDefaultSetting();
            }
            if (PART_Reset_Ssh.IsChecked.Value)
            {
                i++;
                itemSetting = DbItemSettingSsh.FromDefault();
                itemSetting.SetDefaultSetting();
            }
            if (PART_Reset_Telnet.IsChecked.Value)
            {
                i++;
                itemSetting = DbItemSettingTelnet.FromDefault();
                itemSetting.SetDefaultSetting();
            }

            MainWindow.ShowNoticeDialog("提示", i == 0 ? "至少选择一个要重置的项目" : "所选的项目重置重置成功");
        }
    }
}