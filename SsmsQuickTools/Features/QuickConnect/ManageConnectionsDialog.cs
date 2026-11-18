using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 快速连接管理器（Quick Tools &gt; Manage Quick Connections...）：列出 connections.json 中的连接，
    /// 允许创建、编辑、测试和删除，而无需手动编辑 JSON。每次保存都会重写整个文件
    /// （SQL Server 密码以加密形式写入）。
    /// </summary>
    internal sealed class ManageConnectionsDialog : Form
    {
        private readonly ConnectionCatalog _catalog;

        private readonly ListBox _list = new ListBox();
        private readonly TextBox _nameBox = new TextBox();
        private readonly TextBox _serverBox = new TextBox();
        private readonly TextBox _databaseBox = new TextBox();
        private readonly TextBox _userBox = new TextBox();
        private readonly TextBox _passwordBox = new TextBox();
        private readonly ComboBox _authBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox _showPasswordBox = new CheckBox { Text = "显示", AutoSize = true };
        private readonly Label _statusLabel = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        private readonly Button _deleteButton = new Button { Text = "删除", AutoSize = true, MinimumSize = new Size(80, 26) };

        private List<ConnectionEntry> _entries = new List<ConnectionEntry>();

        /// <summary>加载到编辑器中的条目的名称；null 表示新条目。</summary>
        private string _currentName;

        private bool _loading;

        public ManageConnectionsDialog(ConnectionCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

            Text = "SSMS Quick Tools - Quick Connections";
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(820, 480);
            MinimumSize = new Size(820, 480);

            BuildLayout();
            WireEvents();
            ReloadList(selectName: null);

            SetStatus("文件: " + _catalog.ConfigPath);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Padding = new Padding(12),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // --- 左列：列表 + 新建/删除 ---
            var listPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            listPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            listPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            listPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            listPanel.Controls.Add(new Label { Text = "连接", AutoSize = true, Margin = new Padding(0, 0, 0, 4) }, 0, 0);

            _list.Dock = DockStyle.Fill;
            _list.IntegralHeight = false;
            _list.Margin = new Padding(0, 0, 10, 6);
            listPanel.Controls.Add(_list, 0, 1);

            var listButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
            var newButton = new Button { Text = "新建", AutoSize = true, MinimumSize = new Size(80, 26), Margin = new Padding(0, 0, 6, 0) };
            newButton.Click += (s, e) => ClearEditor();
            listButtons.Controls.Add(newButton);
            listButtons.Controls.Add(_deleteButton);
            listPanel.Controls.Add(listButtons, 0, 2);

            root.Controls.Add(listPanel, 0, 0);

            // --- 右列：表单 ---
            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8 };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var i = 0; i < 6; i++)
            {
                fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 提示
            fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 填充

            AddField(fields, 0, "名称:", _nameBox);
            AddField(fields, 1, "服务器:", _serverBox);
            AddField(fields, 2, "数据库:", _databaseBox);

            _authBox.Items.AddRange(new object[] { "Windows 身份验证", "SQL Server 身份验证" });
            _authBox.SelectedIndex = 0;
            _authBox.Margin = new Padding(0, 3, 0, 6);
            _authBox.Width = 240;
            _authBox.Anchor = AnchorStyles.Left;
            AddField(fields, 3, "身份验证:", _authBox, fill: false);

            AddField(fields, 4, "用户名:", _userBox);

            _passwordBox.UseSystemPasswordChar = true;
            _passwordBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            var passwordRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
            passwordRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            passwordRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _passwordBox.Margin = new Padding(0, 3, 6, 6);
            passwordRow.Controls.Add(_passwordBox, 0, 0);
            _showPasswordBox.Anchor = AnchorStyles.Left;
            _showPasswordBox.Margin = new Padding(0, 3, 0, 6);
            passwordRow.Controls.Add(_showPasswordBox, 1, 0);
            AddField(fields, 5, "密码:", passwordRow);

            var hint = new Label
            {
                Text = "密码使用 DPAPI 加密保存（仅限当前 Windows 账户、本机）。"
                    + "若将文件复制到其他计算机，连接时会再次要求输入密码。",
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 10, 0, 0),
            };
            fields.Controls.Add(hint, 0, 6);
            fields.SetColumnSpan(hint, 2);

            root.Controls.Add(fields, 1, 0);

            // --- 底部栏：状态 + 操作按钮 ---
            root.Controls.Add(_statusLabel, 0, 1);
            _statusLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _statusLabel.Margin = new Padding(0, 8, 0, 0);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 0),
            };

            var closeButton = new Button { Text = "关闭", AutoSize = true, MinimumSize = new Size(90, 30), DialogResult = DialogResult.Cancel };
            var saveButton = new Button { Text = "保存", AutoSize = true, MinimumSize = new Size(90, 30) };
            var testButton = new Button { Text = "测试连接", AutoSize = true, MinimumSize = new Size(120, 30) };
            saveButton.Click += OnSaveClick;
            testButton.Click += OnTestClick;

            actions.Controls.Add(closeButton);
            actions.Controls.Add(saveButton);
            actions.Controls.Add(testButton);
            root.Controls.Add(actions, 1, 1);

            Controls.Add(root);
            CancelButton = closeButton;
            AcceptButton = saveButton;
        }

        private static void AddField(TableLayoutPanel table, int row, string label, Control field, bool fill = true)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, row);
            if (fill)
            {
                field.Dock = DockStyle.Fill;
            }

            table.Controls.Add(field, 1, row);
        }

        private void WireEvents()
        {
            _list.SelectedIndexChanged += OnListSelectionChanged;
            _authBox.SelectedIndexChanged += (s, e) => UpdateAuthEnabled();
            _showPasswordBox.CheckedChanged += (s, e) => _passwordBox.UseSystemPasswordChar = !_showPasswordBox.Checked;
            _deleteButton.Click += OnDeleteClick;
        }

        private void ReloadList(string selectName)
        {
            _entries = _catalog.Connections.ToList();

            _loading = true;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (var entry in _entries)
                {
                    var suffix = entry.Authentication == ConnectionAuthentication.SqlServer
                        ? "  (SQL: " + entry.UserName + ")"
                        : string.Empty;
                    _list.Items.Add(entry.Name + suffix);
                }
            }
            finally
            {
                _list.EndUpdate();
                _loading = false;
            }

            if (selectName != null)
            {
                var index = _entries.FindIndex(e => string.Equals(e.Name, selectName, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    _list.SelectedIndex = index;
                }
            }
            else if (_list.Items.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            else
            {
                ClearEditor();
            }

            _deleteButton.Enabled = _list.SelectedIndex >= 0;
        }

        private void OnListSelectionChanged(object sender, EventArgs e)
        {
            if (_loading || _list.SelectedIndex < 0 || _list.SelectedIndex >= _entries.Count)
            {
                return;
            }

            LoadEntry(_entries[_list.SelectedIndex]);
            _deleteButton.Enabled = true;
        }

        private void LoadEntry(ConnectionEntry entry)
        {
            _loading = true;
            try
            {
                _currentName = entry.Name;
                _nameBox.Text = entry.Name;
                _serverBox.Text = entry.Server;
                _databaseBox.Text = entry.Database;
                _authBox.SelectedIndex = entry.Authentication == ConnectionAuthentication.SqlServer ? 1 : 0;
                _userBox.Text = entry.UserName ?? string.Empty;
                _passwordBox.Text = entry.Password ?? string.Empty;
                _showPasswordBox.Checked = false;
            }
            finally
            {
                _loading = false;
            }

            UpdateAuthEnabled();

            if (entry.NeedsPassword)
            {
                SetStatus("此连接未保存密码：连接时会要求输入密码（也可在此处输入并保存）。");
            }
        }

        private void ClearEditor()
        {
            _loading = true;
            try
            {
                _currentName = null;
                _list.ClearSelected();
                _nameBox.Text = string.Empty;
                _serverBox.Text = string.Empty;
                _databaseBox.Text = string.Empty;
                _authBox.SelectedIndex = 0;
                _userBox.Text = string.Empty;
                _passwordBox.Text = string.Empty;
                _showPasswordBox.Checked = false;
            }
            finally
            {
                _loading = false;
            }

            UpdateAuthEnabled();
            _deleteButton.Enabled = false;
            _nameBox.Focus();
        }

        private void UpdateAuthEnabled()
        {
            if (_loading)
            {
                return;
            }

            var isSql = _authBox.SelectedIndex == 1;
            _userBox.Enabled = isSql;
            _passwordBox.Enabled = isSql;
            _showPasswordBox.Enabled = isSql;
        }

        private ConnectionEntry BuildEntryFromFields()
        {
            var entry = new ConnectionEntry
            {
                Name = _nameBox.Text.Trim(),
                Server = _serverBox.Text.Trim(),
                Database = _databaseBox.Text.Trim(),
                Authentication = _authBox.SelectedIndex == 1 ? ConnectionAuthentication.SqlServer : ConnectionAuthentication.Windows,
                UserName = _userBox.Text.Trim(),
                Password = _passwordBox.Text,
            };

            if (entry.Name.Length == 0)
            {
                throw new ArgumentException("连接必须有名称。");
            }

            if (entry.Server.Length == 0)
            {
                throw new ArgumentException("连接必须有服务器。");
            }

            if (entry.Database.Length == 0)
            {
                throw new ArgumentException("连接必须有数据库。");
            }

            if (entry.Authentication == ConnectionAuthentication.SqlServer && entry.UserName.Length == 0)
            {
                throw new ArgumentException("SQL Server 身份验证需要用户名。");
            }

            return entry;
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            ConnectionEntry entry;
            try
            {
                entry = BuildEntryFromFields();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var isRename = _currentName != null && !string.Equals(_currentName, entry.Name, StringComparison.OrdinalIgnoreCase);
            var editingSameName = _currentName != null && string.Equals(_currentName, entry.Name, StringComparison.OrdinalIgnoreCase);
            if (!editingSameName && _catalog.FindConnection(entry.Name) != null)
            {
                MessageBox.Show(
                    this,
                    "已存在名为 \"" + entry.Name + "\" 的连接。请使用其他名称或编辑现有连接。",
                    "SSMS Quick Tools",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                if (isRename)
                {
                    // 重命名 = 删除旧名称 + 插入新名称（同一次保存会重写整个文件，
                    // 因此磁盘上不会留下中间状态）。
                    _catalog.Remove(_currentName);
                }

                var stored = _catalog.AddOrUpdate(entry);
                ReloadList(stored.Name);
                LoadEntry(stored);
                SetStatus("已保存: " + stored.Name);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _entries.Count)
            {
                return;
            }

            var entry = _entries[_list.SelectedIndex];
            var confirm = MessageBox.Show(
                this,
                "确定要从 connections.json 中删除连接 \"" + entry.Name + "\" 吗？",
                "SSMS Quick Tools",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            try
            {
                _catalog.Remove(entry.Name);
                _currentName = null;
                ReloadList(selectName: null);
                SetStatus("已删除: " + entry.Name);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "删除失败: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnTestClick(object sender, EventArgs e)
        {
            ConnectionEntry entry;
            try
            {
                entry = BuildEntryFromFields();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (entry.NeedsPassword)
            {
                MessageBox.Show(
                    this,
                    "请输入密码后再测试连接。",
                    "SSMS Quick Tools",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                _passwordBox.Focus();
                return;
            }

            UseWaitCursor = true;
            try
            {
                QuickConnectionFactory.Test(entry);
                MessageBox.Show(
                    this,
                    "连接成功: " + entry.Server + " / " + entry.Database,
                    "SSMS Quick Tools",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "连接失败:\r\n" + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private void SetStatus(string text)
        {
            _statusLabel.Text = text;
        }
    }
}
