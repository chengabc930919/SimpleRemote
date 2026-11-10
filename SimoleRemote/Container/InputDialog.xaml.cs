using System.Windows;

namespace SimpleRemote.Container
{
    /// <summary>
    /// 通用文本输入对话框（重命名、修改权限等场景使用）。
    /// 项目原有的 MessageDialog 是以覆盖层方式实现且不阻塞，不能用来取值，
    /// 所以这里用一个独立的模态窗口。
    /// 第二个输入框默认隐藏，用于"权限 + 属主"这类需要两个值的场景。
    /// </summary>
    public partial class InputDialog : Window
    {
        public InputDialog()
        {
            InitializeComponent();
        }

        private InputDialog(string title, string prompt, string defaultValue,
                            string prompt2, string defaultValue2)
            : this()
        {
            Title = title;
            Text_Prompt.Text = prompt;
            Text_Value.Text = defaultValue ?? string.Empty;

            if (prompt2 != null)
            {
                Text_Prompt2.Text = prompt2;
                Text_Prompt2.Visibility = Visibility.Visible;
                Text_Value2.Text = defaultValue2 ?? string.Empty;
                Text_Value2.Visibility = Visibility.Visible;
            }

            Loaded += (sender, e) =>
            {
                Text_Value.Focus();
                Text_Value.SelectAll();
            };
        }

        /// <summary>第一个输入框的文本</summary>
        public string Value
        {
            get { return Text_Value.Text; }
        }

        /// <summary>第二个输入框的文本（未显示时为空串）</summary>
        public string Value2
        {
            get { return Text_Value2.Visibility == Visibility.Visible ? Text_Value2.Text : string.Empty; }
        }

        /// <summary>单输入框版本。用户取消时返回 null。</summary>
        public static string Show(Window owner, string title, string prompt, string defaultValue)
        {
            InputDialog dialog = new InputDialog(title, prompt, defaultValue, null, null);
            if (owner != null && !ReferenceEquals(owner, dialog)) dialog.Owner = owner;
            bool? result = dialog.ShowDialog();
            return result == true ? dialog.Value : null;
        }

        /// <summary>双输入框版本。用户取消时返回 false。</summary>
        public static bool Show(Window owner, string title,
                                string prompt, string defaultValue,
                                string prompt2, string defaultValue2,
                                out string value1, out string value2)
        {
            InputDialog dialog = new InputDialog(title, prompt, defaultValue, prompt2, defaultValue2);
            if (owner != null && !ReferenceEquals(owner, dialog)) dialog.Owner = owner;
            bool? result = dialog.ShowDialog();
            value1 = result == true ? dialog.Value : null;
            value2 = result == true ? dialog.Value2 : null;
            return result == true;
        }

        private void Button_OK_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void Button_Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
