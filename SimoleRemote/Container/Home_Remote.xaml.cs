using MahApps.Metro.Controls.Dialogs;
using Microsoft.Win32;
using SimpleRemote.Container.RemoteSetting;
using SimpleRemote.Controls;
using SimpleRemote.Core;
using SimpleRemote.Modes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DragDrop = SimpleRemote.Controls.WpfDragDrop.DragDrop;

namespace SimpleRemote.Container
{
    /// <summary>
    /// Home_Tree.xaml 的交互逻辑
    /// </summary>
    public partial class Home_Remote : UserControl
    {
        private SettingControl _currentSetControl;
        private SettingRdp PART_SettingRdp;
        private SettingSsh PART_SettingSsh;
        private SettingTelnet PART_SettingTelnet;

        /// <summary>批量选择集合（TreeView 原生单选，这里另外维护一份多选集合）</summary>
        private readonly List<RemoteTreeViewItem> _batchSelected = new List<RemoteTreeViewItem>();
        /// <summary>Shift 区间选择的锚点</summary>
        private RemoteTreeViewItem _batchAnchor;
        /// <summary>密码显示状态切换时用于抑制联动（复位明文/密文时用）</summary>
        private bool _passwordDisplaySyncing;

        public Home_Remote()
        {
            InitializeComponent();

            //TreeViewItem 会吞掉左键；此外拖拽行为(dd:DragDrop.IsDragSource)在
            //PreviewMouseLeftButtonDown 里也可能把事件标记为已处理。
            //因此这里用 handledEventsToo:true 直接挂预览事件，保证一定能收到。
            PART_RemoteTree.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(TreeView_PreviewMouseDown), true);

            RemoteItems.LoadTree(PART_RemoteTree);

            PART_SettingSsh = new SettingSsh();
            PART_SettingRdp = new SettingRdp();
            PART_SettingTelnet = new SettingTelnet();

            DragDrop.SetDropHandler(PART_RemoteTree, new RemoteTreeDropTarget());
            DragDrop.SetDropTargetAdornerBrush(PART_RemoteTree, new SolidColorBrush(Color.FromRgb(33, 150, 243)));
        }

        /// <summary>
        /// 左键批量选择。必须在隧道阶段(PreviewMouseDown)处理，并且要能收到"已被标记为 Handled"的事件：
        /// 1) TreeViewItem 会在 OnMouseLeftButtonDown 里吞掉左键；
        /// 2) 拖拽行为也会在 PreviewMouseLeftButtonDown 里做选中干预。
        /// 取点击节点时不依赖命中测试，直接从事件的 OriginalSource 沿视觉树向上找，最稳。
        /// </summary>
        private void TreeView_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            RemoteTreeViewItem clicked = FindTreeItem(e.OriginalSource as DependencyObject);
            if (clicked == null)
            {
                //点在空白处：退出批量状态
                ClearBatchSelected();
                return;
            }

            ModifierKeys modifiers = Keyboard.Modifiers;
            if ((modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                ToggleBatchSelected(clicked);
                _batchAnchor = clicked;
            }
            else if ((modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                SelectBatchRange(_batchAnchor ?? clicked, clicked);
            }
            else
            {
                ClearBatchSelected();
            }
        }

        /// <summary>从点击到的可视元素向上找到所属的树节点</summary>
        private RemoteTreeViewItem FindTreeItem(DependencyObject source)
        {
            DependencyObject node = source;
            while (node != null && !ReferenceEquals(node, PART_RemoteTree))
            {
                RemoteTreeViewItem item = node as RemoteTreeViewItem;
                if (item != null) return item;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        private void TreeView_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.RightButton != MouseButtonState.Pressed) return;

            Point point = e.GetPosition(PART_RemoteTree);
            RemoteTreeViewItem element = PART_RemoteTree.GetElementFromPoint<RemoteTreeViewItem>(point);
            Dictionary<string, MenuItem> menuItemKeyValues = new Dictionary<string, MenuItem>();
            foreach (var item in PART_RemoteTree.ContextMenu.Items)
            {
                MenuItem menuItem = item as MenuItem;
                if (menuItem != null)
                {
                    menuItem.IsEnabled = true;//将所有右键菜单启用
                    menuItemKeyValues.Add(menuItem.Name, menuItem);
                }
            }

            //文件上传下载只对 SSH 服务器开放（SFTP 基于 SSH）
            //注意：该菜单项在"新建"子菜单内，不在顶层，所以不能从 menuItemKeyValues 里取，
            //直接用 x:Name 生成的字段引用。
            MenuItem_NewFileTransfer.IsEnabled = element != null && element.RemoteType == RemoteType.ssh;

            if (element != null)
            {
                //右键落在批量集合之外的条目上时先退出批量状态，避免"删错对象"
                if (!_batchSelected.Contains(element)) ClearBatchSelected();

                element.IsSelected = true;
                if (element.RemoteType == RemoteType.dir)
                {
                    menuItemKeyValues["MenuItem_Link"].IsEnabled = false;
                    menuItemKeyValues["MenuItem_LinkBackend"].IsEnabled = false;
                    menuItemKeyValues["MenuItem_LinkSeparate"].IsEnabled = false;
                }
            }
            else
            {
                TreeViewItem item = PART_RemoteTree.SelectedItem as TreeViewItem;
                if (item != null) item.IsSelected = false;
                menuItemKeyValues["MenuItem_Link"].IsEnabled = false;
                menuItemKeyValues["MenuItem_LinkBackend"].IsEnabled = false;
                menuItemKeyValues["MenuItem_LinkSeparate"].IsEnabled = false;
                menuItemKeyValues["MenuItem_Rename"].IsEnabled = false;
                menuItemKeyValues["MenuItem_Delete"].IsEnabled = false;
            }

            //删除菜单的文字随批量选择的数量变化
            MenuItem menuItemDelete;
            if (menuItemKeyValues.TryGetValue("MenuItem_Delete", out menuItemDelete))
            {
                menuItemDelete.Header = _batchSelected.Count > 1 ? $"删除选中的 {_batchSelected.Count} 项" : "删除";
            }
        }

        private void NewRemoteItem(RemoteTreeViewItem selectItem, RemoteType type, string name = null)
        {
            if (name == null)
            {
                if (type == RemoteType.dir) name = "新建目录";
                if (type == RemoteType.rdp) name = "新建RDP连接";
                if (type == RemoteType.ssh) name = "新建SSH连接";
                if (type == RemoteType.telnet) name = "新建Telnet连接";
            }

            var treeViewItem = RemoteItems.Insert(type, selectItem, name);
            treeViewItem.UpdateLayout();
            treeViewItem.HeaderEdit(Home_Tree_EditHeaderClosing);
        }
        private async void DeleteRemoteItem(RemoteTreeViewItem selectItem)
        {
            MainWindow mainWindow = Window.GetWindow(this) as MainWindow;
            if (mainWindow == null) return;

            //存在批量选择时按批量删除处理
            if (_batchSelected.Count > 0)
            {
                int count = _batchSelected.Count;
                var batchResult = await mainWindow.ShowMessageAsync(
                    "提示",
                    $"是否要删除选中的 {count} 个条目？\n（选中的目录会连同其中的全部条目一起删除）",
                    MessageDialogStyle.AffirmativeAndNegative);
                if (batchResult != MessageDialogResult.Affirmative) return;

                int deleted = RemoteItems.DeleteMany(_batchSelected);
                ClearBatchSelected();
                MainWindow.ShowNoticeDialog("提示", $"已删除 {deleted} 个条目。");
                return;
            }

            if (selectItem == null) return;
            var result = await mainWindow.ShowMessageAsync("提示", $"是否要删除 “{selectItem.Header}”", MessageDialogStyle.AffirmativeAndNegative);
            if (result == MessageDialogResult.Affirmative)
            {
                RemoteItems.Delete(selectItem);
            }
        }

        private void MenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                MenuItem menuItem = sender as MenuItem;
                if (menuItem == null) return;
                RemoteTreeViewItem selectItem = (RemoteTreeViewItem)PART_RemoteTree.SelectedItem;
                if (menuItem.Name == "MenuItem_NewDir") NewRemoteItem(selectItem, RemoteType.dir);
                else if (menuItem.Name == "MenuItem_Newrdp") NewRemoteItem(selectItem, RemoteType.rdp);
                else if (menuItem.Name == "MenuItem_Newssh") NewRemoteItem(selectItem, RemoteType.ssh);
                else if (menuItem.Name == "MenuItem_NewTelnet") NewRemoteItem(selectItem, RemoteType.telnet);
                else if (menuItem.Name == "MenuItem_Delete") DeleteRemoteItem(selectItem);
                else if (menuItem.Name == "MenuItem_Link") RemoteItems.Open(selectItem, DbItemSetting.OPEN_TAB);
                else if (menuItem.Name == "MenuItem_LinkBackend") RemoteItems.Open(selectItem, DbItemSetting.OPEN_TAB_BACKSTAGE);
                else if (menuItem.Name == "MenuItem_LinkSeparate") RemoteItems.Open(selectItem, DbItemSetting.OPEN_WINDOW);
                else if (menuItem.Name == "MenuItem_Rename") selectItem.HeaderEdit(Home_Tree_EditHeaderClosing);
                else if (menuItem.Name == "MenuItem_Shear") RemoteItems.Shear(selectItem);
                else if (menuItem.Name == "MenuItem_Copy") RemoteItems.Copy(selectItem);
                else if (menuItem.Name == "MenuItem_Paste") RemoteItems.Paste(selectItem);
                else if (menuItem.Name == "MenuItem_SelectAll") SelectBatchAll();
                else if (menuItem.Name == "MenuItem_NewFileTransfer") RemoteItems.OpenFileTransfer(selectItem, DbItemSetting.OPEN_DEFAULT);
            }
            catch (Exception ex)
            {
                MainWindow.ShowMessageDialog("错误", ex.Message);
            }
        }

        private void Home_Tree_EditHeaderClosing(object sender, CancelEditEventArgs e)
        {
            e.Cancel = true;
            RemoteTreeViewItem treeItem = sender as RemoteTreeViewItem;
            if (treeItem == null) return;

            if (string.IsNullOrEmpty(e.NewValue))
            {
                MainWindow.ShowNoticeDialog("提示", "名称不能为空");
                return;
            }

            if (treeItem.RemoteType == RemoteType.dir)
            {
                RemoteItems.GetItemDirectory(treeItem.uuid);
                RemoteItems.ItemDirectory.Name = e.NewValue;
                RemoteItems.UpdateItemDirectory();
            }
            else if (RemoteItems.ItemRemoteLink != null && RemoteItems.ItemRemoteLink.Id == treeItem.uuid)
            {
                RemoteItems.ItemRemoteLink.Name = e.NewValue;
                RemoteItems.UpdateItemRemoteLink();
                TextBox_Name.Text = e.NewValue;
            }

            RemoteItems.SetItemName(treeItem, e.NewValue);
        }

        private void TreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue != null)
            {
                RemoteTreeViewItem selectItem = (RemoteTreeViewItem)e.NewValue;

                if (selectItem.RemoteType != RemoteType.dir)
                {
                    ScrollViewer.Visibility = Visibility.Visible;

                    //切换条目前，先把明文态下的编辑写回，避免丢失
                    if (PART_ShowPassword.IsChecked == true && RemoteItems.ItemRemoteLink != null)
                    {
                        RemoteItems.ItemRemoteLink.Password = TextBox_PasswordPlain.Text;
                        RemoteItems.UpdateItemRemoteLink();
                    }

                    RemoteItems.GetItemRemoteLink(selectItem.uuid);
                    ScrollViewer.DataContext = RemoteItems.ItemRemoteLink;
                    ResetPasswordDisplay();
                    TextBox_Password.Password = RemoteItems.ItemRemoteLink.Password;
                    TextBox_Name.Text = RemoteItems.ItemRemoteLink.Name;
                    TextBox_Password.IsEnabled = true;

                    _currentSetControl?.UnLoaded();
                    Grid_PrivateKey.Visibility = Visibility.Collapsed;
                    if (selectItem.RemoteType == RemoteType.rdp)
                    {
                        _currentSetControl = PART_SettingRdp;
                    }
                    if (selectItem.RemoteType == RemoteType.ssh)
                    {
                        //加载私钥
                        if (RemoteItems.ItemRemoteLink.PrivateKey == null)
                            CheckBox_PrivateKey.IsChecked = false;
                        else
                            CheckBox_PrivateKey.IsChecked = true;
                        CheckBox_PrivateKey_Click(null, null);
                        _currentSetControl = PART_SettingSsh;
                        Grid_PrivateKey.Visibility = Visibility.Visible;
                    }
                    if (selectItem.RemoteType == RemoteType.telnet)
                    {
                        _currentSetControl = PART_SettingTelnet;
                    }
                    Expander_Setting.Content = _currentSetControl;
                    _currentSetControl?.Loaded(RemoteItems.ItemRemoteLink);
                }
                else ScrollViewer.Visibility = Visibility.Collapsed;
            }
        }

        private void TreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                Point point = e.GetPosition(PART_RemoteTree);
                RemoteTreeViewItem element = PART_RemoteTree.GetElementFromPoint<RemoteTreeViewItem>(point);
                if (element != null)
                {
                    if (element.IsHeaderEdit == false && element.RemoteType != RemoteType.dir)
                    {
                        RemoteItems.Open((RemoteTreeViewItem)PART_RemoteTree.SelectedItem, DbItemSetting.OPEN_DEFAULT);
                    }
                }
            }
            catch (Exception ex)
            {
                MainWindow.ShowMessageDialog("错误", ex.Message);
            }
        }

        private void TreeView_KeyDown(object sender, KeyEventArgs e)
        {
            var selectItem = PART_RemoteTree.SelectedItem as RemoteTreeViewItem;
            if (selectItem != null)
            {
                if (e.Key == Key.F2)
                {
                    selectItem.HeaderEdit(Home_Tree_EditHeaderClosing);
                }
                if (e.Key == Key.Delete)
                {
                    DeleteRemoteItem(selectItem);
                }
                if (e.Key == Key.Enter)
                {
                    if (selectItem == null) return;
                    if (selectItem.RemoteType == RemoteType.dir)
                    {
                        selectItem.IsExpanded = !selectItem.IsExpanded;
                    }
                    else
                    {
                        RemoteItems.Open((RemoteTreeViewItem)PART_RemoteTree.SelectedItem, DbItemSetting.OPEN_DEFAULT);
                    }
                }
            }
            //Esc 退出批量选择
            if (e.Key == Key.Escape)
            {
                ClearBatchSelected();
                e.Handled = true;
            }
            //Ctrl
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.A)
                {
                    SelectBatchAll();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.C) RemoteItems.Copy(selectItem);
                if (e.Key == Key.X) RemoteItems.Shear(selectItem);
                if (e.Key == Key.V) RemoteItems.Paste(selectItem);
            }
            //Ctrl+Shift
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                if (e.Key == Key.N) NewRemoteItem(selectItem, RemoteType.dir);
                if (e.Key == Key.R) NewRemoteItem(selectItem, RemoteType.rdp);
                if (e.Key == Key.S) NewRemoteItem(selectItem, RemoteType.ssh);
                if (e.Key == Key.T) NewRemoteItem(selectItem, RemoteType.telnet);
            }
        }

        private void TextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender == TextBox_Name)
            {
                if (string.IsNullOrEmpty(TextBox_Name.Text))
                {
                    MainWindow.ShowNoticeDialog("提示", "名称不能为空。");
                    TextBox_Name.Text = RemoteItems.ItemRemoteLink.Name;
                    return;
                }
                else
                {
                    RemoteItems.ItemRemoteLink.Name = TextBox_Name.Text;
                    if (PART_RemoteTree.SelectedItem != null)
                    {
                        RemoteItems.UpdateItemRemoteLink();
                        RemoteItems.SetItemName((RemoteTreeViewItem)PART_RemoteTree.SelectedItem, RemoteItems.ItemRemoteLink.Name);
                        return;
                    }
                }
            }

            if (sender == TextBox_Password)
            {
                RemoteItems.ItemRemoteLink.Password = TextBox_Password.Password;
            }

            if (sender == TextBox_PasswordPlain && RemoteItems.ItemRemoteLink != null)
            {
                RemoteItems.ItemRemoteLink.Password = TextBox_PasswordPlain.Text;
            }

            RemoteItems.UpdateItemRemoteLink();
        }

        /// <summary>
        /// 密码显示/隐藏切换：勾选时用 TextBox 明文显示（可选中、可 Ctrl+C 复制），
        /// 取消勾选时回到 PasswordBox 密文显示。
        /// </summary>
        private void PART_ShowPassword_Changed(object sender, RoutedEventArgs e)
        {
            if (_passwordDisplaySyncing) return;

            if (PART_ShowPassword.IsChecked == true)
            {
                TextBox_PasswordPlain.Text = TextBox_Password.Password;
                TextBox_PasswordPlain.Visibility = Visibility.Visible;
                TextBox_Password.Visibility = Visibility.Collapsed;
                TextBox_PasswordPlain.Focus();
                TextBox_PasswordPlain.SelectAll();
            }
            else
            {
                TextBox_Password.Password = TextBox_PasswordPlain.Text;
                TextBox_PasswordPlain.Visibility = Visibility.Collapsed;
                TextBox_Password.Visibility = Visibility.Visible;
            }

            if (RemoteItems.ItemRemoteLink != null)
            {
                RemoteItems.ItemRemoteLink.Password = TextBox_Password.Password;
            }
        }

        /// <summary>复位为密文显示（切换条目时调用）</summary>
        private void ResetPasswordDisplay()
        {
            _passwordDisplaySyncing = true;
            try
            {
                PART_ShowPassword.IsChecked = false;
                TextBox_PasswordPlain.Text = string.Empty;
                TextBox_PasswordPlain.Visibility = Visibility.Collapsed;
                TextBox_Password.Visibility = Visibility.Visible;
            }
            finally
            {
                _passwordDisplaySyncing = false;
            }
        }

        private void MyExpander_IsExpanded(object sender, RoutedEventArgs e)
        {
            RemoteItems.UpdateItemRemoteLink();
        }

        public void Save()
        {
            UserSettings.HomeRemoteTreeView_Width = Grid_Main.ColumnDefinitions[0].Width;
            RemoteItems.UpdateExpandTreeItem();
        }

        private void GetExpandTreeItem(ref List<string> list, ItemCollection items)
        {
            foreach (RemoteTreeViewItem item in items)
            {
                if (item.Items.Count > 0)
                {
                    GetExpandTreeItem(ref list, item.Items);
                }
                if(item.IsExpanded) list.Add(item.uuid);
            }
        }


        private void Button_PrivateKey_Upload_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog op = new OpenFileDialog();
            //op.InitialDirectory=默认的打开路径
            op.RestoreDirectory = true;
            op.Filter = "所有文件(*.*)|*.*";
            op.ShowDialog();
            if (!string.IsNullOrEmpty(op.FileName))
            {
                FileInfo fileInfo = new FileInfo(op.FileName);
                if (fileInfo.Length <= 10000)
                {
                    RemoteItems.ItemRemoteLink.PrivateKey = File.ReadAllText(op.FileName);
                    TextBox_PrivateKey.Text = RemoteItems.ItemRemoteLink.PrivateKey;
                    RemoteItems.UpdateItemRemoteLink();
                }
                else MainWindow.ShowMessageDialog("错误", "密钥文件不能大于10000个字节");
            }
        }

        private void CheckBox_PrivateKey_Click(object sender, RoutedEventArgs e)
        {
            if (CheckBox_PrivateKey.IsChecked.Value)
            {
                TextBox_PrivateKey.Visibility = Visibility.Visible;
                //改用私钥认证时密码作废，同时把明文显示复位为密文
                ResetPasswordDisplay();
                TextBox_Password.IsEnabled = false;
                TextBox_Password.Password = null;
                RemoteItems.ItemRemoteLink.Password = null;
                if (RemoteItems.ItemRemoteLink.PrivateKey == null)
                {
                    RemoteItems.ItemRemoteLink.PrivateKey = "";
                }
                TextBox_PrivateKey.Text = RemoteItems.ItemRemoteLink.PrivateKey;
            }
            else
            {
                TextBox_PrivateKey.Visibility = Visibility.Collapsed;
                TextBox_Password.IsEnabled = true;
                RemoteItems.ItemRemoteLink.PrivateKey = null;
            }
            if (sender != null)
            {
                RemoteItems.UpdateItemRemoteLink();
            }
        }

        private void SelectionCommand_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            //RemoteItems.Screening(Text_Screen.Text);
        }

        private void Text_Screen_TextChanged(object sender, TextChangedEventArgs e)
        {
            //筛选会重建全部节点，原有批量选择已失效，先清空
            ClearBatchSelected();
            RemoteItems.Screening(Text_Screen.Text);
        }

        #region 批量选择

        /// <summary>
        /// 设置批量选择状态。除了依赖属性（供模板高亮）之外，同时改字重，
        /// 这样即使模板触发器异常也能看到哪几项被选中，便于确认功能是否生效。
        /// </summary>
        private static void SetBatchSelected(RemoteTreeViewItem item, bool selected)
        {
            if (item == null) return;
            item.IsMultiSelected = selected;
            item.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        }

        /// <summary>清空批量选择状态</summary>
        private void ClearBatchSelected()
        {
            foreach (RemoteTreeViewItem item in _batchSelected) SetBatchSelected(item, false);
            _batchSelected.Clear();
            _batchAnchor = null;
        }

        /// <summary>切换单个条目的批量选择状态</summary>
        private void ToggleBatchSelected(RemoteTreeViewItem item)
        {
            if (item == null) return;
            if (_batchSelected.Remove(item))
            {
                SetBatchSelected(item, false);
                return;
            }
            _batchSelected.Add(item);
            SetBatchSelected(item, true);
        }

        /// <summary>选中当前可见（已展开）的全部条目</summary>
        private void SelectBatchAll()
        {
            ClearBatchSelected();
            foreach (RemoteTreeViewItem item in GetVisibleItems())
            {
                SetBatchSelected(item, true);
                _batchSelected.Add(item);
            }

            //给出明确反馈，便于确认批量选择确实生效
            if (_batchSelected.Count == 0)
            {
                MainWindow.ShowNoticeDialog("提示", "当前没有可选择的条目。");
                return;
            }
            MainWindow.ShowNoticeDialog("提示", $"已选中 {_batchSelected.Count} 项，按 Delete 键或右键「删除」即可批量删除。");
        }

        /// <summary>按显示顺序选中 anchor 到 target 之间的全部条目</summary>
        private void SelectBatchRange(RemoteTreeViewItem anchor, RemoteTreeViewItem target)
        {
            if (anchor == null || target == null) return;

            List<RemoteTreeViewItem> list = GetVisibleItems();
            int begin = list.IndexOf(anchor);
            int end = list.IndexOf(target);

            ClearBatchSelected();
            if (begin < 0 || end < 0)//锚点不在当前可见范围内时退化为单选
            {
                ToggleBatchSelected(target);
                _batchAnchor = target;
                return;
            }

            for (int i = Math.Min(begin, end); i <= Math.Max(begin, end); i++)
            {
                SetBatchSelected(list[i], true);
                _batchSelected.Add(list[i]);
            }
            _batchAnchor = anchor;
        }

        /// <summary>按显示顺序取出当前可见的条目（已展开的节点才递归其子项）</summary>
        private List<RemoteTreeViewItem> GetVisibleItems()
        {
            List<RemoteTreeViewItem> list = new List<RemoteTreeViewItem>();
            AddVisibleItems(list, PART_RemoteTree.Items);
            return list;
        }

        private static void AddVisibleItems(List<RemoteTreeViewItem> list, ItemCollection items)
        {
            foreach (object obj in items)
            {
                RemoteTreeViewItem item = obj as RemoteTreeViewItem;
                if (item == null) continue;
                list.Add(item);
                if (item.IsExpanded) AddVisibleItems(list, item.Items);
            }
        }

        #endregion
    }
}