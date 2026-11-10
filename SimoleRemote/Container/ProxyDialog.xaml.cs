using SimpleRemote.Modes;
using System.Windows;

namespace SimpleRemote.Container
{
    /// <summary>
    /// 新增/编辑一台全局代理服务器（SSH 跳板机）。
    /// </summary>
    public partial class ProxyDialog : Window
    {
        private readonly DbItemProxyServer _item;

        public ProxyDialog()
        {
            InitializeComponent();
        }

        private ProxyDialog(DbItemProxyServer item)
            : this()
        {
            _item = item;
            Title = string.IsNullOrEmpty(item.Id) ? "新增代理服务器" : "编辑代理服务器";

            Text_Name.Text = item.Name ?? string.Empty;
            Text_Host.Text = item.Host ?? string.Empty;
            Text_Port.Text = (item.Port <= 0 ? 22 : item.Port).ToString();
            Text_User.Text = item.UserName ?? string.Empty;
            Text_Password.Password = item.Password ?? string.Empty;
            Check_IsDefault.IsChecked = item.IsDefault;

            Loaded += (sender, e) =>
            {
                if (string.IsNullOrEmpty(Text_Host.Text)) Text_Host.Focus();
                else Text_Name.Focus();
            };
        }

        /// <summary>
        /// 弹出对话框编辑一台代理服务器。用户确认返回 true，
        /// 编辑结果写回传入的 item（Id 为空表示新增）。
        /// </summary>
        public static bool Show(Window owner, DbItemProxyServer item)
        {
            ProxyDialog dialog = new ProxyDialog(item);
            if (owner != null && !ReferenceEquals(owner, dialog)) dialog.Owner = owner;
            return dialog.ShowDialog() == true;
        }

        private void Button_OK_Click(object sender, RoutedEventArgs e)
        {
            string host = (Text_Host.Text ?? string.Empty).Trim();
            if (host.Length == 0)
            {
                Text_Error.Text = "主机不能为空。";
                Text_Host.Focus();
                return;
            }

            int port;
            if (!int.TryParse((Text_Port.Text ?? string.Empty).Trim(), out port) || port <= 0 || port > 65535)
            {
                Text_Error.Text = "端口必须是 1~65535 之间的数字。";
                Text_Port.Focus();
                return;
            }

            string user = (Text_User.Text ?? string.Empty).Trim();
            if (user.Length == 0)
            {
                Text_Error.Text = "用户名不能为空。";
                Text_User.Focus();
                return;
            }

            _item.Name = (Text_Name.Text ?? string.Empty).Trim();
            _item.Host = host;
            _item.Port = port;
            _item.UserName = user;
            _item.Password = Text_Password.Password;
            _item.IsDefault = Check_IsDefault.IsChecked == true;

            DialogResult = true;
        }

        private void Button_Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
