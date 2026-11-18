using System.Drawing;
using System.Windows.Forms;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 当没有已保存的密码（或文件中的 DPAPI 密文无法在当前账户/计算机上解密）时，
    /// 要求输入 SQL Server 连接的密码。
    /// </summary>
    internal sealed class PasswordPromptDialog : Form
    {
        private readonly TextBox _passwordBox;
        private readonly CheckBox _rememberBox;

        public PasswordPromptDialog(ConnectionEntry entry)
        {
            Text = "SSMS Quick Tools - SQL Server 密码";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(460, 190);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 4,
                Padding = new Padding(14),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = new Label
            {
                Text = $"{entry.Name}\r\n{entry.Server} · {entry.Database} · 用户 {entry.UserName}",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10),
            };
            layout.Controls.Add(header, 0, 0);
            layout.SetColumnSpan(header, 2);

            var passwordLabel = new Label
            {
                Text = "密码:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 6, 0),
            };
            layout.Controls.Add(passwordLabel, 0, 1);

            _passwordBox = new TextBox
            {
                UseSystemPasswordChar = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 3, 0, 6),
            };
            layout.Controls.Add(_passwordBox, 1, 1);

            _rememberBox = new CheckBox
            {
                Text = "保存密码（使用 DPAPI 为本 Windows 用户加密）",
                AutoSize = true,
                Checked = true,
                Margin = new Padding(0, 4, 0, 0),
            };
            layout.Controls.Add(_rememberBox, 1, 2);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 10, 0, 0),
            };

            var okButton = new Button { Text = "连接", AutoSize = true, MinimumSize = new Size(90, 28) };
            var cancelButton = new Button
            {
                Text = "取消",
                AutoSize = true,
                MinimumSize = new Size(90, 28),
                DialogResult = DialogResult.Cancel,
            };
            okButton.Click += OnOkClick;

            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(okButton);
            layout.Controls.Add(buttons, 0, 3);
            layout.SetColumnSpan(buttons, 2);

            Controls.Add(layout);
            AcceptButton = okButton;
            CancelButton = cancelButton;

            Shown += (s, e) => _passwordBox.Focus();
        }

        public string Password => _passwordBox.Text;

        public bool RememberPassword => _rememberBox.Checked;

        private void OnOkClick(object sender, System.EventArgs e)
        {
            if (_passwordBox.Text.Length == 0)
            {
                MessageBox.Show(this, "请输入密码。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _passwordBox.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
