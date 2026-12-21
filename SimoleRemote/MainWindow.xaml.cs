using MahApps.Metro.Controls;
using MahApps.Metro.Controls.Dialogs;
using SimpleRemote.Container;
using SimpleRemote.Controls;
using SimpleRemote.Controls.Dragablz;
using SimpleRemote.Controls.Notifications;
using SimpleRemote.Controls.Notifications.Controls;
using SimpleRemote.Controls.NotifyIconWpf;
using SimpleRemote.Core;
using SimpleRemote.Modes;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleRemote
{
    /// <summary>
    /// MainWindow.xaml 的交互逻辑
    /// </summary>
    public partial class MainWindow : MetroWindow
    {
        private Home PART_Home;
        private TaskbarIcon PART_TaskbarIcon;
        private bool _isExiting;
        private bool _remoteTabsReleased;

        public MainWindow()
        {
            InitializeComponent();
            //初始化控件
            MainTabControl.ClosingItemCallback = MainTabControl_ClosingItem;
            PART_Noice.Manager = new NotificationMessageManager();
            try
            {
                UserSettings.Init();
                Width = UserSettings.MainWindow_Width;
                Height = UserSettings.MainWindow_Height;
                if (UserSettings.MainWindow_Maximize) WindowState = WindowState.Maximized;

                PART_Home = new Home();
                MainTabControl.Visibility = Visibility.Collapsed;
                TabItem_Home.Content = PART_Home;

                if (!DatabaseServices.Open(null))
                {
                    LoginStartDialog loginStartDialog = new LoginStartDialog();
                    Grid.SetColumnSpan(loginStartDialog, 3);
                    PART_Main.Children.Add(loginStartDialog);
                    loginStartDialog.OnLoginClick += (sender, password) =>
                    {
                        PART_Main.Children.Remove(loginStartDialog);
                        DatabaseServices.Open(password);
                        MainTabControl.Visibility = Visibility.Visible;
                        PART_Home.Init();
                    };
                }
                else
                {
                    MainTabControl.Visibility = Visibility.Visible;
                    PART_Home.Init();
                }
            }
            catch (Exception e)
            {
                ShowMessageDialog("错误", e.Message, true);
            }
        }

        private void MetroWindow_Loaded(object sender, RoutedEventArgs e)
        {
            WindowButtonCommands.MaxButtonClick += WindowButtonCommands_MaxButtonClick;
        }

        /// <summary>主窗口将被关闭 </summary>
        private void MetroWindow_Closed(object sender, EventArgs e)
        {
            _isExiting = true;
            ReleaseRemoteTabsForExit();
            CloseNotifyIcon();
            foreach (Window win in App.Current.Windows) if (win != this) win.Close();//关闭所有子窗口

            PART_Home?.Save();
            UserSettings.MainWindow_Maximize = WindowState == WindowState.Maximized;
            if (!UserSettings.MainWindow_Maximize)
            {
                UserSettings.MainWindow_Width = Width;
                UserSettings.MainWindow_Height = Height;
            }
            UserSettings.Save();
        }

        private void MetroWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting && PART_TaskbarIcon != null)
            {
                e.Cancel = true;
                Visibility = Visibility.Hidden;
                PART_TaskbarIcon.ShowBalloonTip("提示：", "应用程序在后台运行", BalloonIcon.Info);
                return;
            }

            _isExiting = true;
            ReleaseRemoteTabsForExit();
            CloseNotifyIcon();
        }

        /// <summary>
        /// 显示托盘图标
        /// </summary>
        public void ShowNotifyIcon()
        {
            if (PART_TaskbarIcon != null) return;
            PART_TaskbarIcon = new TaskbarIcon();
            PART_TaskbarIcon.ToolTipText = "SimpleRemote";//最小化到托盘时，鼠标点击时显示的文本
            PART_TaskbarIcon.Icon = new System.Drawing.Icon(CommonServices.GetResourceStream("Icon/Logo.ico"));//程序图标
            //构建菜单
            ContextMenu menu = new ContextMenu();
            menu.MinWidth = 100;
            MenuItem menuItem = new MenuItem { Header = "退出" };
            menuItem.Click += (s, e) => ExitApplication();
            menu.Items.Add(menuItem);
            PART_TaskbarIcon.ContextMenu = menu;

            PART_TaskbarIcon.TrayLeftMouseDown += (s, e) =>
            {
                if (IsVisible) Visibility = Visibility.Hidden;
                else
                {
                    Visibility = Visibility.Visible;
                    Activate();
                }
            };
        }

        /// <summary>
        /// 关闭托盘图标
        /// </summary>
        public void CloseNotifyIcon()
        {
            if (PART_TaskbarIcon == null) return;
            PART_TaskbarIcon.CloseBalloon();
            PART_TaskbarIcon.Dispose();
            PART_TaskbarIcon = null;
        }

        /// <summary>真正退出程序，并统一释放远程连接与托盘资源。</summary>
        private void ExitApplication()
        {
            if (_isExiting) return;

            _isExiting = true;
            Close();
        }

        /// <summary>退出时只释放一次全部远程标签。</summary>
        private void ReleaseRemoteTabsForExit()
        {
            if (_remoteTabsReleased) return;

            _remoteTabsReleased = true;
            CloseRemoteTabs(null);
        }

        /// <summary>
        /// 显示通知
        /// </summary>
        public static void ShowNoticeDialog(string title, string message)
        {
            MainWindow main = Application.Current.MainWindow as MainWindow;
            if (main == null) return;

           NotificationMessage notification = null;
            notification = new NotificationMessage
            {
                Message = message,
                BadgeText = title,
                AccentBrush = new SolidColorBrush(Color.FromRgb(51, 115, 242)),
                Background = Brushes.White,
                Foreground = Brushes.Black,
                FontSize = 14,
                Animates = true,
                AnimationInDuration = 0.2,
                AnimationOutDuration = 0.5,
                Buttons = new ObservableCollection<object>
                {
                    new NotificationMessageButton()
                    {
                        Content = "关闭",
                        Callback = button =>
                        {
                            main.PART_Noice.Manager.Dismiss(notification);
                        }
                    },
                }
            };
            Task.Delay(5000).ContinueWith(m => main.PART_Noice.Manager.Dismiss(notification), TaskScheduler.FromCurrentSynchronizationContext());
            main.PART_Noice.Manager.Queue(notification);
        }

        /// <summary>在主窗口显示提示框 </summary>
        public static async void ShowMessageDialog(string title, string message, bool exit = false, MessageDialogStyle style = MessageDialogStyle.Affirmative)
        {
            MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                mainWindow.MainTabControl.IsEnabled = false;
                await mainWindow.ShowMessageAsync(title, message, style);
                mainWindow.MainTabControl.IsEnabled = true;
                if (exit) mainWindow.ExitApplication();
            }
        }

        /// <summary>在主窗口添加选项卡</summary>
        public static RemoteTabItem AddTabItem(string header, UserControl userControl, bool jump = false)
        {
            MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                RemoteTabItem tabItem = new RemoteTabItem();
                tabItem.Header = header;
                tabItem.Content = userControl;
                mainWindow.MainTabControl.Items.Add(tabItem);
                if (jump) mainWindow.MainTabControl.SelectedItem = tabItem;
                return tabItem;
            }
            return null;
        }

        /// <summary>在主窗口选中选项卡</summary>
        public static void SelectedTabItem(RemoteTabItem tabItem)
        {
            if (tabItem != null)
            {
                MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
                if (mainWindow != null) mainWindow.MainTabControl.SelectedItem = tabItem;
            }
        }

        /// <summary>在主窗口移除选项卡</summary>
        public static void RemoveTabItem(RemoteTabItem tabItem)
        {
            if (tabItem != null)
            {
                MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
                if (mainWindow != null) mainWindow.MainTabControl.Items.Remove(tabItem);
                tabItem.Closed?.Invoke(tabItem);
            }
        }

        #region 标签右键菜单

        /// <summary>
        /// 给一个远程标签建右键菜单：关闭其他 / 关闭全部 / 打开文件管理。
        /// 每个标签一个独立菜单实例，用闭包捕获 tabItem，
        /// 这样不用在事件里再判断"当前点的是哪个标签"。
        /// </summary>
        private static ContextMenu BuildTabContextMenu(RemoteTabItem tabItem)
        {
            ContextMenu menu = new ContextMenu();

            MenuItem closeOthers = new MenuItem { Header = "关闭其他" };
            MenuItem closeAll = new MenuItem { Header = "关闭全部" };
            MenuItem openFile = new MenuItem { Header = "打开文件管理" };

            closeOthers.Click += (sender, e) => CloseRemoteTabs(tabItem);
            closeAll.Click += (sender, e) => CloseRemoteTabs(null);
            openFile.Click += (sender, e) => OpenFileManagerForTab(tabItem);

            menu.Items.Add(closeOthers);
            menu.Items.Add(closeAll);
            menu.Items.Add(new Separator());
            menu.Items.Add(openFile);

            //可用状态按"弹出这一刻"的真实情况算，不能建菜单时就算死
            menu.Opened += (sender, e) =>
            {
                closeOthers.IsEnabled = CountRemoteTabs(tabItem) > 0;
                closeAll.IsEnabled = CountRemoteTabs(null) > 0;

                bool canOpenFile = tabItem.LinkSettings != null
                    && tabItem.ItemSetting != null
                    && tabItem.LinkSettings.Type == (int)RemoteType.ssh
                    && !tabItem.IsFileTransfer;

                openFile.IsEnabled = canOpenFile;
                openFile.ToolTip = canOpenFile
                    ? "为这个服务器打开文件上传下载页面"
                    : (tabItem.IsFileTransfer ? "当前标签就是文件管理页面" : "仅 SSH 服务器支持文件管理");
            };

            return menu;
        }

        /// <summary>
        /// 在标签条上点右键。
        ///
        /// 为什么不用 TabItem.ContextMenu：Dragablz 的标签头是由 DragablzItem 的模板渲染的，
        /// TabItem 本体不一定在视觉树上，WPF 沿视觉树往上找 ContextMenu 就会找不到，
        /// 表现就是"右键没反应"。所以这里自己在预览阶段判定点中了哪个标签，再手动弹出。
        /// </summary>
        private void MainTabControl_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            RemoteTabItem tabItem = FindRemoteTabItem(e.OriginalSource as DependencyObject);
            if (tabItem == null) return;   // 点在主页标签或空白处，交给默认处理

            e.Handled = true;

            ContextMenu menu = BuildTabContextMenu(tabItem);
            menu.PlacementTarget = MainTabControl;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        /// <summary>从被点的元素反查它属于哪个远程标签；查不到返回 null</summary>
        private RemoteTabItem FindRemoteTabItem(DependencyObject source)
        {
            DragablzItem dragablzItem = null;

            //1) 沿视觉树向上：TabItem 本体在树上就直接拿
            DependencyObject node = source;
            while (node != null && !ReferenceEquals(node, MainTabControl))
            {
                RemoteTabItem direct = node as RemoteTabItem;
                if (direct != null) return direct;

                if (dragablzItem == null) dragablzItem = node as DragablzItem;
                node = VisualTreeHelper.GetParent(node);
            }

            if (dragablzItem == null) return null;

            //2) Dragablz 的容器：先试 DataContext / Content
            RemoteTabItem byDataContext = dragablzItem.DataContext as RemoteTabItem;
            if (byDataContext != null) return byDataContext;

            RemoteTabItem byContent = dragablzItem.Content as RemoteTabItem;
            if (byContent != null) return byContent;

            //3) 兜底：用容器或内容去比对，把 DragablzItem 映射回 TabItem
            foreach (object obj in MainTabControl.Items)
            {
                RemoteTabItem item = obj as RemoteTabItem;
                if (item == null) continue;

                object container = MainTabControl.ItemContainerGenerator.ContainerFromItem(item);
                if (ReferenceEquals(container, dragablzItem)) return item;
                if (ReferenceEquals(item.Content, dragablzItem.Content)) return item;
            }

            return null;
        }
        /// <summary>数远程标签数量；except 表示不计数的那一个（传 null 表示全数）</summary>
        private static int CountRemoteTabs(RemoteTabItem except)
        {
            MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow == null) return 0;

            int count = 0;
            foreach (object obj in mainWindow.MainTabControl.Items)
            {
                RemoteTabItem item = obj as RemoteTabItem;
                if (item == null) continue;
                if (ReferenceEquals(item, except)) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 关闭远程标签。except 为 null 表示关闭全部，否则关闭除它以外的所有。
        /// 先收集再删（不能边遍历 Items 边删），关闭统一走 RemoveTabItem，
        /// 保证每个标签的 Release() 只被调用一次。
        /// </summary>
        private static void CloseRemoteTabs(RemoteTabItem except)
        {
            MainWindow mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow == null) return;

            List<RemoteTabItem> targets = new List<RemoteTabItem>();
            foreach (object obj in mainWindow.MainTabControl.Items)
            {
                RemoteTabItem item = obj as RemoteTabItem;
                if (item == null) continue;
                if (ReferenceEquals(item, except)) continue;
                targets.Add(item);
            }

            foreach (RemoteTabItem item in targets)
            {
                RemoveTabItem(item);
            }

            //关闭全部：界面退回主页；关闭其他：留在原标签
            if (except != null) mainWindow.MainTabControl.SelectedItem = except;
            else mainWindow.MainTabControl.SelectedItem = mainWindow.TabItem_Home;
        }

        /// <summary>为标签对应的服务器打开文件上传下载页面（仅 SSH）</summary>
        private static void OpenFileManagerForTab(RemoteTabItem tabItem)
        {
            if (tabItem == null || tabItem.LinkSettings == null || tabItem.ItemSetting == null) return;

            try
            {
                RemoteTabControl remoteControl = new RemoteTabControl();
                remoteControl.Open(tabItem.LinkSettings, tabItem.ItemSetting, true, RemoteOpenKind.FileTransfer);
            }
            catch (Exception e)
            {
                ShowNoticeDialog("提示", "打开文件管理失败：" + e.Message);
            }
        }

        #endregion
        private void WindowButtonCommands_MaxButtonClick(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (WindowState == WindowState.Normal)//准备点击最大化按钮
            {
                IRemoteControl remoteControl = MainTabControl.SelectedContent as RemoteTabControl;
                if (remoteControl != null)
                {
                    bool state = remoteControl.FullScreen(true);
                    if (state) e.Cancel = true;
                }
            }
        }

        private void MainTabControl_ClosingItem(ItemActionCallbackArgs<TabablzControl> args)
        {
            RemoteTabItem tabItem = args.DragablzItem.Content as RemoteTabItem;
            if (tabItem != null)
            {
                tabItem.Closed?.Invoke(tabItem);
            }
        }
    }
}