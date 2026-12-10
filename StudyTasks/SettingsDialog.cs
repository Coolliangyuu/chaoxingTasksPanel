using static StudyTasks.UiText;

namespace StudyTasks;

internal sealed class SettingsDialog : Form
{
    private readonly ComboBox source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, AccessibleName = T("更新源", "Update source") };
    private readonly Button check = Form1.MakeButton(T("检查更新", "Check for updates"), true);
    private readonly Label result = new() { Dock = DockStyle.Fill, Text = T("选择更新源后，点击「检查更新」。", "Choose an update source and select Check for updates.") };
    private readonly LinkLabel releasePage = new() { Text = T("打开发行页", "Open releases"), AutoSize = true, Visible = false };
    private CancellationTokenSource? activeCheck;
    private int releaseSource;
    private readonly Button testNotification = Form1.MakeButton(T("测试通知", "Test notification"));
    private readonly Label notificationResult = new() { Width = 300, Height = 42, Margin = new Padding(4, 4, 0, 0) };

    internal SettingsDialog(Func<Task<NotificationResult>>? sendTest = null)
    {
        Text = T("学习通作业看板 · 设置", "Chaoxing Assignments · Settings");
        Icon = Program.WindowIcon;
        Font = new Font("Microsoft YaHei UI", 10F);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(660, 595);

        var languages = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160,
            AccessibleName = T("界面语言", "Display language"), Margin = new Padding(0, 4, 12, 0) };
        languages.Items.AddRange(["简体中文", "English"]);
        languages.SelectedIndex = AppPreferences.Current.Language == "en" ? 1 : 0;
        var languageNote = new Label { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        void UpdateLanguageNote() => languageNote.Text = (languages.SelectedIndex == 1) != English
            ? T("重启应用后生效", "Applies after restarting the app") : "";
        languages.SelectedIndexChanged += (_, _) =>
        {
            string previous = AppPreferences.Current.Language;
            try
            {
                AppPreferences.Current.Language = languages.SelectedIndex == 1 ? "en" : "zh-CN";
                AppPreferences.Current.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppPreferences.Current.Language = previous;
                languages.Enabled = false;
                MessageBox.Show(this, T("语言设置未能保存，请重新打开设置后重试。", "Could not save the language. Reopen Settings and try again."), Text);
            }
            UpdateLanguageNote();
        };
        UpdateLanguageNote();
        var languageRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        languageRow.Controls.AddRange([new Label { Text = T("界面语言", "Display language"), AutoSize = true,
            Margin = new Padding(0, 8, 10, 0) }, languages, languageNote]);

        source.Items.AddRange(["GitHub", "Gitee"]);
        source.SelectedIndex = UpdateService.LoadSource();
        releaseSource = source.SelectedIndex;
        source.SelectedIndexChanged += (_, _) =>
        {
            UpdateService.SaveSource(source.SelectedIndex);
            releaseSource = source.SelectedIndex;
            result.Text = T("点击「检查更新」查询当前更新源。", "Select Check for updates to query the selected source.");
            releasePage.Visible = false;
        };
        check.Click += async (_, _) => await CheckLatest();
        releasePage.LinkClicked += (_, _) => OpenReleasePage();

        var update = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        update.Controls.Add(new Label { Text = T("更新源", "Update source"), AutoSize = true, Margin = new Padding(0, 8, 10, 0) });
        source.Margin = new Padding(0, 4, 12, 0);
        update.Controls.AddRange([source, check]);

        var log = Form1.MakeButton(T("查看更新日志", "View changelog"));
        log.Click += (_, _) =>
        {
            using var dialog = new VersionLogDialog();
            dialog.ShowDialog(this);
        };
        var close = Form1.MakeButton(T("关闭", "Close"));
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.AddRange([log, close]);

        var startup = new CheckBox { Text = T("登录 Windows 后自动启动（收起到通知区域）", "Start with Windows and minimize to the system tray"), AutoSize = true };
        try { startup.Checked = StartupIntegration.Enabled; }
        catch (System.Security.SecurityException) { startup.Enabled = false; }
        bool restoringStartup = false;
        startup.CheckedChanged += (_, _) =>
        {
            if (restoringStartup) return;
            try
            {
                StartupIntegration.SetEnabled(startup.Checked);
                AppPreferences.Current.StartupPromptHandled = true;
                AppPreferences.Current.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                restoringStartup = true;
                startup.Checked = !startup.Checked;
                restoringStartup = false;
                MessageBox.Show(this, T("开机启动设置未能保存，请重试。", "Could not save the startup setting. Try again."), Text);
            }
        };
        var reminders = new CheckBox { Text = T("开启作业截止提醒（应用运行期间）", "Remind me of assignment deadlines while the app is running"), AutoSize = true, Checked = AppPreferences.Current.RemindersEnabled };
        reminders.CheckedChanged += (_, _) =>
        {
            bool previous = AppPreferences.Current.RemindersEnabled;
            try { AppPreferences.Current.RemindersEnabled = reminders.Checked; AppPreferences.Current.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppPreferences.Current.RemindersEnabled = previous;
                MessageBox.Show(this, T("提醒设置未能保存，请重试。", "Could not save the reminder setting. Try again."), Text);
            }
        };
        var times = Form1.MakeButton(T("修改提醒时间", "Reminder times"));
        times.Click += (_, _) =>
        {
            using var dialog = new ReminderTimesDialog();
            dialog.ShowDialog(this);
        };
        testNotification.AccessibleName = T("测试通知", "Test notification");
        testNotification.Click += async (_, _) =>
        {
            testNotification.Enabled = false;
            notificationResult.Text = T("正在发送测试通知…", "Sending test notification…");
            try
            {
                var response = await (sendTest?.Invoke() ?? NotificationService.SendTest(null));
                if (IsDisposed) return;
                notificationResult.Text = response.Success ? T("已发送，请留意 Windows 通知。", "Sent. Check your Windows notifications.") : T("发送失败，请查看错误提示。", "Could not send the notification. See the error message.");
                if (!response.Success) MessageBox.Show(this, response.Message + T("\n\n请检查 Windows 设置 → 系统 → 通知，以及勿扰模式。", "\n\nCheck Settings → System → Notifications, and Do not disturb."), T("测试通知", "Test notification"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { if (!IsDisposed) testNotification.Enabled = true; }
        };
        var reminderActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        reminderActions.Controls.AddRange([times, testNotification, notificationResult]);
        var automatic = new CheckBox { Text = T("启动时自动检查更新", "Check for updates at startup"), AutoSize = true,
            Checked = AppPreferences.Current.AutoCheckUpdates };
        bool restoringAutomatic = false;
        automatic.CheckedChanged += (_, _) =>
        {
            if (restoringAutomatic) return;
            bool previous = AppPreferences.Current.AutoCheckUpdates;
            try { AppPreferences.Current.AutoCheckUpdates = automatic.Checked; AppPreferences.Current.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppPreferences.Current.AutoCheckUpdates = previous;
                restoringAutomatic = true;
                automatic.Checked = previous;
                restoringAutomatic = false;
                MessageBox.Show(this, T("自动检查更新设置未能保存，请重试。", "Could not save the update setting. Try again."), Text);
            }
        };
        var automaticDescription = new Label { Dock = DockStyle.Fill,
            Text = T("启动时检查所选更新源；GitHub 连接失败时自动尝试 Gitee。发现新版本后询问是否前往下载。", "Check the selected source at startup. If GitHub is unavailable, try Gitee. Ask before opening the download page.") };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 11, Padding = new Padding(22, 18, 22, 13) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.Controls.Add(new Label { AutoSize = true, Text = T($"当前版本 v{UpdateService.CurrentVersion.ToString(3)}", $"Current version v{UpdateService.CurrentVersion.ToString(3)}") }, 0, 0);
        layout.Controls.Add(languageRow, 0, 1);
        layout.Controls.Add(startup, 0, 2);
        layout.Controls.Add(reminders, 0, 3);
        layout.Controls.Add(reminderActions, 0, 4);
        layout.Controls.Add(automatic, 0, 5);
        layout.Controls.Add(automaticDescription, 0, 6);
        layout.Controls.Add(update, 0, 7);
        layout.Controls.Add(result, 0, 8);
        layout.Controls.Add(releasePage, 0, 9);
        layout.Controls.Add(actions, 0, 10);
        Controls.Add(layout);
        FormClosed += (_, _) => activeCheck?.Cancel();
    }

    private async Task CheckLatest()
    {
        if (activeCheck is not null) return;
        using var cancellation = new CancellationTokenSource();
        activeCheck = cancellation;
        source.Enabled = check.Enabled = false;
        releasePage.Visible = false;
        result.Text = T($"正在查询 {source.SelectedItem}…", $"Checking {source.SelectedItem}…");
        try
        {
            var update = await UpdateService.Check(source.SelectedIndex, cancellation.Token);
            if (IsDisposed || cancellation.IsCancellationRequested) return;
            releaseSource = update.Source;
            string prefix = update.Notice;
            if (update.Failure is not null)
                result.Text = prefix + T($"检查更新失败。{update.Failure}。", $"Update check failed. {update.Failure}.");
            else if (update.Latest is null)
                result.Text = prefix + T("该来源暂时没有可识别的正式版本。", "No recognizable stable release at this source.");
            else if (update.HasUpdate)
                result.Text = prefix + T($"发现新版本 v{update.Latest.ToString(3)}，可打开发行页下载。", $"Version {update.Latest.ToString(3)} is available on the releases page.");
            else
                result.Text = prefix + T($"当前已是最新版本（v{UpdateService.CurrentVersion.ToString(3)}）。", $"You’re on the latest version (v{UpdateService.CurrentVersion.ToString(3)}).");
            releasePage.Text = T($"打开{update.SourceName}发行页", $"Open {update.SourceName} releases");
            releasePage.Visible = update.Failure is not null || update.Latest is null || update.HasUpdate;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            activeCheck = null;
            if (!IsDisposed) source.Enabled = check.Enabled = true;
        }
    }

    private void OpenReleasePage()
    {
        if (!UpdateService.OpenReleasePage(releaseSource)) result.Text = T("无法打开系统浏览器。", "Could not open the browser.");
    }
}



