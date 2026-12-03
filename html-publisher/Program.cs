using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HtmlPublisher
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings settings;
            try { settings = Settings.Load(); }
            catch (Exception e)
            {
                MessageBox.Show("无法读取配置文件，将使用默认设置。\n" + e.Message, "HTML 文库发布器");
                settings = new Settings();
            }
            Application.Run(new PublisherWindow(settings));
        }
    }

    internal sealed class PublisherWindow : Form
    {
        private readonly Settings settings;
        private readonly TextBox repository = new TextBox();
        private readonly ComboBox category = new ComboBox();
        private readonly ListView files = new ListView();
        private readonly Label state = new Label();
        private readonly TextBox log = new TextBox();
        private readonly Button connect = MakeButton("连接仓库");
        private readonly Button authorization = MakeButton("授权设置");
        private readonly Button add = MakeButton("选择 HTML");
        private readonly Button remove = MakeButton("移除所选");
        private readonly Button upload = MakeButton("上传并发布", true);
        private readonly Button refresh = MakeButton("刷新发布状态");
        private readonly Button website = MakeButton("打开在线文库");
        private readonly Button actions = MakeButton("发布日志");
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 10000 };
        private GitHubClient github;
        private CancellationTokenSource operation;
        private bool checking;
        private bool busy;
        private bool isClosing;
        private string publicationUrl;

        public PublisherWindow(Settings settings)
        {
            this.settings = settings;
            Text = "HTML 文库发布器";
            Font = new Font("Microsoft YaHei UI", 10);
            ForeColor = Color.FromArgb(28, 45, 58);
            BackColor = Color.FromArgb(245, 249, 247);
            ClientSize = new Size(690, 600);
            MinimumSize = new Size(650, 560);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 16), ColumnCount = 1, RowCount = 9 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 62, 40, 36, 40, 0, 46, 30, 85, 40 })
                layout.RowStyles.Add(new RowStyle(height == 0 ? SizeType.Percent : SizeType.Absolute, height == 0 ? 100 : height));
            Controls.Add(layout);
            var header = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Publisher.Logo"))
            using (var image = Image.FromStream(stream))
                header.Controls.Add(new PictureBox { Image = new Bitmap(image), Size = new Size(40, 45), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 12, 0) });
            var title = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            title.Controls.Add(new Label { Text = "HTML 文库发布器", AutoSize = true, Font = new Font(Font.FontFamily, 17, FontStyle.Bold), Margin = Padding.Empty });
            title.Controls.Add(new Label { Text = "上传到 GitHub，自动更新在线文库", AutoSize = true, ForeColor = Color.FromArgb(82, 101, 114), Margin = Padding.Empty });
            header.Controls.Add(title);
            layout.Controls.Add(header, 0, 0);

            var repoRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            repoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            repoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            repoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 216));
            repoRow.Controls.Add(new Label { Text = "仓库", AutoSize = true, Margin = new Padding(0, 8, 0, 0) }, 0, 0);
            repository.Text = settings.Repository;
            repository.Dock = DockStyle.Fill;
            repository.Margin = new Padding(0, 5, 8, 0);
            repoRow.Controls.Add(repository, 1, 0);
            repoRow.Controls.Add(Row(connect, authorization), 2, 0);
            layout.Controls.Add(repoRow, 0, 1);

            var catRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            catRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            catRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            catRow.Controls.Add(new Label { Text = "分类", AutoSize = true, Margin = new Padding(0, 6, 0, 0) }, 0, 0);
            category.DropDownStyle = ComboBoxStyle.DropDown;
            category.Dock = DockStyle.Fill;
            category.MaxLength = 50;
            category.Text = settings.LastCategory;
            catRow.Controls.Add(category, 1, 0);
            layout.Controls.Add(catRow, 0, 2);
            layout.Controls.Add(Row(add, remove), 0, 3);

            files.View = View.Details;
            files.FullRowSelect = true;
            files.HideSelection = false;
            files.Dock = DockStyle.Fill;
            files.Columns.Add("文件（可拖入，支持多选）", 400);
            files.Columns.Add("大小", 100);
            files.Columns.Add("状态", 100);
            layout.Controls.Add(files, 0, 4);
            layout.Controls.Add(Row(upload, refresh, website, actions), 0, 5);
            state.Text = "准备就绪，选择文件和分类后可直接上传。";
            state.AutoSize = false;
            state.Dock = DockStyle.Fill;
            state.AutoEllipsis = true;
            state.Margin = new Padding(0, 3, 0, 0);
            layout.Controls.Add(state, 0, 6);
            log.Multiline = log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.Dock = DockStyle.Fill;
            log.BackColor = Color.White;
            log.BorderStyle = BorderStyle.FixedSingle;
            layout.Controls.Add(log, 0, 7);
            var note = new Label { Text = "分类可直接输入新名称。上传内容会发布到公开文库。", AutoSize = true, ForeColor = Color.FromArgb(82, 101, 114), Margin = new Padding(0, 8, 0, 0) };
            layout.Controls.Add(note, 0, 8);

            connect.Click += async delegate { await ConnectAsync(); };
            authorization.Click += delegate { ConfigureAuthorization(); };
            add.Click += delegate
            {
                using (var picker = new OpenFileDialog { Filter = "HTML 文件|*.html;*.htm", Multiselect = true })
                    if (picker.ShowDialog(this) == DialogResult.OK) AddFiles(picker.FileNames);
            };
            remove.Click += delegate { foreach (ListViewItem item in files.SelectedItems) files.Items.Remove(item); };
            upload.Click += async delegate { await UploadAsync(); };
            refresh.Click += async delegate { await CheckPublicationAsync(); };
            timer.Tick += async delegate { await CheckPublicationAsync(); };
            website.Click += delegate { OpenWebsite(); };
            actions.Click += delegate { Launch(publicationUrl ?? "https://github.com/" + repository.Text.Trim() + "/actions"); };
            DragEnter += delegate(object sender, DragEventArgs e) { if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object sender, DragEventArgs e) { if (!busy) AddFiles((string[])e.Data.GetData(DataFormats.FileDrop)); };
            repository.TextChanged += delegate
            {
                timer.Stop();
                settings.LastCommit = "";
                publicationUrl = null;
                if (github != null) { github.Dispose(); github = null; }
            };
            Shown += async delegate { await ConnectAsync(); };
            FormClosing += delegate
            {
                isClosing = true;
                timer.Stop();
                if (operation != null) operation.Cancel();
                if (github != null) github.Dispose();
            };
            FormClosed += delegate { timer.Dispose(); };
        }

        private static Button MakeButton(string text, bool primary = false)
        {
            var button = new Button
            {
                Text = text, AutoSize = true, Height = 33, MinimumSize = new Size(96, 33),
                Margin = new Padding(0, 0, 8, 0), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Color.FromArgb(24, 88, 73) : Color.White,
                ForeColor = primary ? Color.White : Color.FromArgb(28, 45, 58), Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(216, 226, 223);
            return button;
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 2, 0, 0) };
            row.Controls.AddRange(controls);
            return row;
        }

        private void WriteLog(string message)
        {
            if (isClosing) return;
            state.Text = message.Split('\n')[0];
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message.Replace("\n", Environment.NewLine) + Environment.NewLine);
            if (log.TextLength > 24000) log.Text = log.Text.Substring(log.TextLength - 16000);
        }

        private void SetBusy(bool value)
        {
            busy = value;
            foreach (Control control in new Control[] { repository, category, connect, authorization, add, remove, upload, refresh }) control.Enabled = !value;
            if (value) { timer.Stop(); operation = new CancellationTokenSource(); }
            else { if (operation != null) operation.Dispose(); operation = null; }
        }

        private void AddFiles(string[] paths)
        {
            try
            {
                foreach (string path in paths)
                {
                    var file = new FileInfo(path);
                    if (!file.Exists || !new[] { ".html", ".htm" }.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                        throw new ArgumentException("请选择 .html 或 .htm 文件。");
                    if (file.Length == 0 || file.Length > GitHubClient.MaximumFileSize) throw new ArgumentException("单个文件须在 1 字节至 25 MB 之间。");
                    if (files.Items.Cast<ListViewItem>().Any(existing => string.Equals((string)existing.Tag, file.FullName, StringComparison.OrdinalIgnoreCase))) continue;
                    var item = new ListViewItem(file.Name) { Tag = file.FullName };
                    item.SubItems.Add((file.Length / 1024d).ToString("0.0") + " KB");
                    item.SubItems.Add("待上传");
                    files.Items.Add(item);
                }
                WriteLog("已选择 " + files.Items.Count + " 个 HTML 文件。");
            }
            catch (Exception e) { ReportError(e); }
        }

        private async Task EnsureConnectionAsync(CancellationToken stop)
        {
            if (github != null) return;
            string token = settings.UseGitLogin ? await GitLogin.ReadTokenAsync(stop) : settings.ReadToken();
            github = new GitHubClient(repository.Text.Trim(), token);
        }

        private async Task ConnectAsync()
        {
            if (busy || checking) return;
            SetBusy(true);
            try
            {
                WriteLog("正在连接 GitHub 仓库…");
                await EnsureConnectionAsync(operation.Token);
                var plan = await github.PlanAsync(new string[0], "未分类", operation.Token);
                string current = category.Text;
                category.Items.Clear();
                category.Items.AddRange(plan.Categories.Cast<object>().ToArray());
                category.Text = current;
                settings.Repository = repository.Text.Trim();
                settings.Save();
                WriteLog("已连接 " + settings.Repository + "，分支 main，可选择已有分类或输入新分类。");
            }
            catch (Exception e)
            {
                if (github != null) { github.Dispose(); github = null; }
                ReportError(e);
            }
            finally { if (!isClosing) SetBusy(false); }
        }

        private async Task UploadAsync()
        {
            if (busy || checking) return;
            if (files.Items.Count == 0) { WriteLog("请先选择需要上传的 HTML 文件。"); return; }
            SetBusy(true);
            string previousCommit = settings.LastCommit;
            try
            {
                string group = GitHubClient.ValidateCategory(category.Text);
                settings.Repository = repository.Text.Trim();
                settings.LastCategory = group;
                settings.Save();
                await EnsureConnectionAsync(operation.Token);
                WriteLog("正在检查远端文件和分类…");
                var paths = files.Items.Cast<ListViewItem>().Select(item => (string)item.Tag).ToArray();
                var plan = await github.PlanAsync(paths, group, operation.Token);
                if (plan.Files.Count == 0)
                {
                    foreach (ListViewItem item in files.Items) item.SubItems[2].Text = "已同步";
                    WriteLog("所有文件与 GitHub 内容一致，已跳过重复上传。");
                    return;
                }
                if (plan.Replaced > 0 && MessageBox.Show(this, "同分类下有 " + plan.Replaced + " 个同名文件，将更新其内容。\n\n是否继续上传？", "更新已有文档", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                {
                    WriteLog("已取消上传。");
                    return;
                }
                var progress = new Progress<string>(WriteLog);
                string commit = await github.PublishAsync(plan, ((IProgress<string>)progress).Report, delegate(string sha)
                {
                    settings.LastCommit = sha;
                    settings.Save();
                }, operation.Token);
                settings.LastCommit = commit;
                settings.Save();
                foreach (ListViewItem item in files.Items) item.SubItems[2].Text = "已提交";
                WriteLog("上传完成，提交 " + commit.Substring(0, 8) + "。正在等待网站发布。" + (plan.Unchanged > 0 ? " 已跳过 " + plan.Unchanged + " 个内容相同的文件。" : ""));
                timer.Start();
            }
            catch (CommitOutcomeUnknownException e) { ReportError(e); timer.Start(); }
            catch (Exception e)
            {
                settings.LastCommit = previousCommit;
                try { settings.Save(); } catch (IOException) { }
                ReportError(e);
            }
            finally { if (!isClosing) SetBusy(false); }
            if (timer.Enabled) await CheckPublicationAsync();
        }

        private async Task CheckPublicationAsync()
        {
            if (busy || checking || isClosing) return;
            checking = true;
            connect.Enabled = authorization.Enabled = upload.Enabled = repository.Enabled = refresh.Enabled = false;
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                {
                    await EnsureConnectionAsync(timeout.Token);
                    var status = await github.GetPublicationAsync(settings.LastCommit, timeout.Token);
                    if (isClosing) return;
                    publicationUrl = status.Url;
                    if (state.Text != status.Message) WriteLog(status.Message);
                    if (status.Finished) timer.Stop();
                }
            }
            catch (Exception e)
            {
                if (!isClosing) WriteLog("状态查询失败，可重试或打开发布日志。 " + e.Message);
            }
            finally
            {
                checking = false;
                if (!isClosing) connect.Enabled = authorization.Enabled = upload.Enabled = repository.Enabled = refresh.Enabled = true;
            }
        }

        private void ConfigureAuthorization()
        {
            using (var window = new AuthorizationWindow(settings))
            {
                if (window.ShowDialog(this) != DialogResult.OK) return;
            }
            if (github != null) { github.Dispose(); github = null; }
            timer.Stop();
            WriteLog("授权设置已保存，请连接仓库。");
        }

        private void OpenWebsite()
        {
            string[] parts = repository.Text.Trim().Split('/');
            if (parts.Length == 2) Launch("https://" + parts[0] + ".github.io/" + parts[1] + "/library/");
        }

        private void Launch(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception e) { ReportError(e); }
        }

        private void ReportError(Exception error)
        {
            if (isClosing) return;
            string message = error is OperationCanceledException ? "请求超时或已取消，请检查网络后重试。" : error.Message;
            WriteLog(message);
            MessageBox.Show(this, message, "HTML 文库发布器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal sealed class AuthorizationWindow : Form
    {
        public AuthorizationWindow(Settings settings)
        {
            Text = "GitHub 授权设置";
            Font = new Font("Microsoft YaHei UI", 10);
            ClientSize = new Size(505, 255);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = false;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 6 };
            Controls.Add(layout);
            var git = new RadioButton { Text = "使用本机 Git 保存的 GitHub 登录", AutoSize = true, Checked = settings.UseGitLogin };
            var personal = new RadioButton { Text = "使用 GitHub Personal Access Token", AutoSize = true, Checked = !settings.UseGitLogin };
            var token = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            try { token.Text = settings.ReadToken(); } catch (CryptographicException) { }
            var hint = new Label { Text = "Token 仅需目标仓库的 Contents 读写权限和 Actions 只读权限。\n保存时使用 Windows 当前用户加密。", AutoSize = true, Margin = new Padding(0, 9, 0, 9) };
            var link = new LinkLabel { Text = "打开 GitHub Token 创建页面", AutoSize = true };
            link.LinkClicked += delegate { Process.Start(new ProcessStartInfo("https://github.com/settings/personal-access-tokens/new") { UseShellExecute = true }); };
            var save = new Button { Text = "保存", AutoSize = true, Anchor = AnchorStyles.Right };
            save.Click += delegate
            {
                try
                {
                    if (personal.Checked && token.Text.Trim().Length == 0) throw new ArgumentException("请填写 Token。");
                    bool oldMode = settings.UseGitLogin;
                    string oldToken = settings.ProtectedToken;
                    try
                    {
                        settings.UseGitLogin = git.Checked;
                        settings.SetToken(token.Text.Trim());
                        settings.Save();
                    }
                    catch { settings.UseGitLogin = oldMode; settings.ProtectedToken = oldToken; throw; }
                    DialogResult = DialogResult.OK;
                }
                catch (Exception e) { MessageBox.Show(this, e.Message, Text); }
            };
            layout.Controls.Add(git); layout.Controls.Add(personal); layout.Controls.Add(token);
            layout.Controls.Add(hint); layout.Controls.Add(link); layout.Controls.Add(save);
            token.Enabled = personal.Checked;
            personal.CheckedChanged += delegate { token.Enabled = personal.Checked; };
            AcceptButton = save;
        }
    }
}
