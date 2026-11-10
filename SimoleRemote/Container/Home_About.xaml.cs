using SimpleRemote.Core;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleRemote.Container
{
    /// <summary>
    /// 关于页：功能一览 + vi 快捷键 + Linux 命令行快捷键。
    /// 原来的图标/作者/主页/邮箱/版本/检查更新已按需求全部移除。
    /// 内容来自 Core/AboutContent.cs，这里只负责排版。
    ///
    /// 排版用 TextBlock（不可选中），每条"快捷键/命令"右边有一个小「复制」按钮，
    /// 点一下就把那一条命令本身复制走。
    /// </summary>
    public partial class Home_About : UserControl
    {
        private static readonly Brush SubTextBrush = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
        private static readonly Brush BulletBrush = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
        private static readonly Brush KeyBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
        private static readonly Brush SubHeaderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));

        /// <summary>左列（快捷键/命令）宽度，与原来一致</summary>
        private const double KeyColumnWidth = 250;

        /// <summary>全局只用一个计时器还原按钮文字，避免每行一个计时器</summary>
        private DispatcherTimer _copyTipTimer;
        private Button _copyTipButton;

        public Home_About()
        {
            InitializeComponent();
            Build();
        }

        /// <summary>
        /// 自动检查更新已随「检查更新」一起移除；保留方法签名只为不改动 Home.xaml.cs 的调用。
        /// 恒返回 false（不需要强制更新）。
        /// </summary>
        public Task<bool> CheckUpdates()
        {
            return Task.FromResult(false);
        }

        #region 单条复制

        /// <summary>复制一条命令；按钮文字临时变成「已复制」，一会儿还原</summary>
        private void CopyOneLine(string text, Button button)
        {
            if (string.IsNullOrEmpty(text)) return;

            //剪贴板失败不弹错误（CLAUDE.md §7.6.1），只用按钮文字给中性提示
            bool ok = ClipboardHelper.SetText(text);

            if (_copyTipButton != null && !ReferenceEquals(_copyTipButton, button))
            {
                _copyTipButton.Content = "复制";
            }

            _copyTipButton = button;
            button.Content = ok ? "已复制" : "再点一次";

            if (_copyTipTimer == null)
            {
                _copyTipTimer = new DispatcherTimer { Interval = System.TimeSpan.FromSeconds(1.2) };
                _copyTipTimer.Tick += (sender, e) =>
                {
                    _copyTipTimer.Stop();
                    if (_copyTipButton != null) _copyTipButton.Content = "复制";
                    _copyTipButton = null;
                };
            }

            _copyTipTimer.Stop();
            _copyTipTimer.Start();
        }

        /// <summary>一行命令右边的小复制按钮</summary>
        private Button CreateCopyButton(string command)
        {
            Button button = new Button
            {
                Content = "复制",
                FontSize = 11,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(10, 0, 0, 0),
                MinWidth = 44,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = KeyBrush,
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = command
            };
            button.Click += (sender, e) => CopyOneLine(command, button);
            return button;
        }

        #endregion

        #region 排版

        private void Build()
        {
            Part_Content.Children.Clear();

            TextBlock title = new TextBlock
            {
                Text = "SimpleRemote",
                FontSize = 24,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 2)
            };
            Part_Content.Children.Add(title);

            TextBlock subtitle = new TextBlock
            {
                Text = "常用快捷键、Linux 常用命令 与 本版本新增功能",
                FontSize = 14,
                Foreground = SubTextBrush,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Part_Content.Children.Add(subtitle);

            foreach (AboutSection section in AboutContent.Build())
            {
                AddSection(section);
            }
        }

        private void AddSection(AboutSection section)
        {
            TextBlock header = new TextBlock
            {
                Text = section.Title,
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 18, 0, 4)
            };
            Part_Content.Children.Add(header);

            Part_Content.Children.Add(new Separator
            {
                Margin = new Thickness(0, 0, 0, 6),
                Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE7))
            });

            if (!string.IsNullOrEmpty(section.Hint))
            {
                Part_Content.Children.Add(new TextBlock
                {
                    Text = section.Hint,
                    FontSize = 12,
                    Foreground = SubTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            foreach (AboutLine line in section.Lines)
            {
                AddLine(line);
            }
        }

        private void AddLine(AboutLine line)
        {
            if (line.IsHeader)
            {
                Part_Content.Children.Add(new TextBlock
                {
                    Text = line.Text,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = SubHeaderBrush,
                    Margin = new Thickness(0, 10, 0, 3)
                });
                return;
            }

            Grid row = new Grid { Margin = new Thickness(0, 1, 0, 1) };

            if (string.IsNullOrEmpty(line.Key))
            {
                //普通条目（功能说明）：整行一个项目符号，没有复制按钮
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                AddCell(row, 0, "•", 13, null, false);
                AddCell(row, 1, line.Text, 13, null, true);
            }
            else
            {
                //快捷键/命令：左列等宽字体，中间说明，最右边一个「复制」按钮
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(KeyColumnWidth) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                AddCell(row, 0, line.Key, 13, "Consolas", false);
                AddCell(row, 1, line.Text, 13, null, true);

                Button copy = CreateCopyButton(line.Key);
                Grid.SetColumn(copy, 2);
                row.Children.Add(copy);
            }

            Part_Content.Children.Add(row);
        }

        private static void AddCell(Grid row, int column, string text, double fontSize, string fontFamily, bool wrap)
        {
            TextBlock block = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Top
            };
            if (column == 0 && fontFamily == null)
            {
                block.Foreground = BulletBrush;
                block.Margin = new Thickness(0, 0, 6, 0);
            }
            if (fontFamily != null)
            {
                block.FontFamily = new FontFamily(fontFamily);
                block.Foreground = KeyBrush;
                block.Margin = new Thickness(0, 0, 10, 0);
            }
            Grid.SetColumn(block, column);
            row.Children.Add(block);
        }

        #endregion
    }
}
