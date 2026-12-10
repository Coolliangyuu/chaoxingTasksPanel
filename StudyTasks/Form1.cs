using static StudyTasks.UiText;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.ComponentModel;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace StudyTasks;

public partial class Form1 : Form
{
    private const string WorkUrl = "https://mooc1-api.chaoxing.com/work/stu-work";
    private const string AlternateWorkUrl = "https://mooc1-api.chaoxing.com/mooc-ans/mooc2/work/all-task";
    private const int HomeworkColumn = 0;
    private const int StatusColumn = 2;
    private const int DeadlineColumn = 3;
    private const int CountdownColumn = 4;
    private const int DetailsColumn = 5;
    private static readonly Color Ink = Color.FromArgb(24, 40, 57);
    private static readonly Color Muted = Color.FromArgb(100, 116, 133);
    private static readonly Color Accent = Color.FromArgb(13, 113, 129);
    private static readonly Color HoverBackground = Color.FromArgb(233, 245, 246);
    private static readonly Color Canvas = Color.FromArgb(243, 247, 250);
    private WebView2 web = CreateBrowserView();
    private CoreWebView2Environment? browserEnvironment;
    private AccountPreferences accounts = AccountPreferences.Load();
    private readonly Dictionary<string, WebView2> accountViews = [];
    private readonly HashSet<string> verifiedAccounts = [];
    private readonly HashSet<string> autoLoginAttempts = [];
    private readonly Dictionary<string, AccountReport> accountReports = [];
    private readonly Dictionary<string, (CancellationTokenSource Cancel, Task Task)> accountChecks = [];
    private AccountManager? accountDialog;
    private string? signingOutProfile;
    private readonly DataGridView grid = new HomeworkGrid();
    private readonly Panel body = new() { Dock = DockStyle.Fill, BackColor = Canvas };
    private readonly Label status = new() { AutoSize = true, ForeColor = Accent };
    private readonly Label detail = new() { Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label summary = new() { AutoSize = true, ForeColor = Ink };
    private readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 134 };
    private readonly Button refresh = MakeButton(T("立即刷新", "Refresh now"), true);
    private readonly Button official = MakeButton(T("学习通网页", "Chaoxing website"));
    private readonly Button dashboard = MakeButton(T("返回作业看板", "Back to dashboard"));
    private readonly Button accountManager = MakeButton(T("账号管理", "Accounts"));
    private readonly Label activeAccount = new() { AutoSize = true, TextAlign = ContentAlignment.MiddleRight, ForeColor = Muted };
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 300000 };
    private readonly Dictionary<(string Profile, string Url), HomeworkDetails> openDetails = [];
    private IReadOnlyList<Homework> tasks = [];
    private int sortColumn = -1;
    private int hoveredRow = -1;
    private bool sortDescending;
    private bool statusIsSignedIn;
    private bool waitingForLogin;
    private bool showOfficial;
    private bool busy;
    private bool accountOperation;
    private bool alternateTried;
    private ulong navigationId;
    private int navigationVersion;
    private DateTimeOffset? lastSync;
    private DateTimeOffset? nextPendingDeadline;
    private readonly ReminderEngine reminders;
    private readonly System.Windows.Forms.Timer reminderTimer = new() { Interval = 15000 };
    private readonly TrayLifetime trayLifetime;
    private readonly CancellationTokenSource startupUpdateCancellation = new();

    public Form1(bool startHidden = false)
    {
        Text = T("学习通 · 作业看板", "Chaoxing · Assignments");
        Icon = Program.WindowIcon;
        Font = new Font("Microsoft YaHei UI", 10F);
        BackColor = Canvas;
        ForeColor = Ink;
        MinimumSize = new Size(800, 550);
        ClientSize = new Size(1280, 800);
        StartPosition = FormStartPosition.CenterScreen;

        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(24, 14, 24, 16) };
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title = new Label { Text = T("学习通作业看板", "Chaoxing Assignments"), Font = new Font(Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 1, 0, 8) };
        title.Font = new Font(title.Font.FontFamily, 21F, FontStyle.Bold);
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        header.Controls.AddRange([title, status]);
        var accountArea = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Top | AnchorStyles.Right, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 8, 0, 0) };
        accountArea.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        accountArea.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        activeAccount.Margin = new Padding(0, 5, 10, 0);
        activeAccount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        accountArea.Controls.Add(activeAccount, 0, 0);
        accountArea.Controls.Add(accountManager, 1, 0);
        var headerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerLayout.Controls.Add(header, 0, 0);
        headerLayout.Controls.Add(accountArea, 1, 0);
        shell.Controls.Add(headerLayout, 0, 0);
        void FitAccountHeader()
        {
            int titleWidth = title.GetPreferredSize(Size.Empty).Width + title.Margin.Horizontal;
            int buttonWidth = accountManager.GetPreferredSize(Size.Empty).Width + accountManager.Margin.Horizontal;
            int available = headerLayout.ClientSize.Width - titleWidth - buttonWidth - activeAccount.Margin.Horizontal - 20;
            activeAccount.MaximumSize = new Size(Math.Max(120, available), 0);
            int titleHeight = title.PreferredHeight + title.Margin.Vertical + status.PreferredHeight + status.Margin.Vertical;
            shell.RowStyles[0].Height = Math.Max(66, Math.Max(titleHeight, accountArea.GetPreferredSize(Size.Empty).Height) + 6);
        }
        headerLayout.SizeChanged += (_, _) => FitAccountHeader();
        activeAccount.SizeChanged += (_, _) => FitAccountHeader();
        UpdateActiveAccount();

        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        if (English) filter.Width = 150;
        filter.Items.AddRange([T("全部作业", "All assignments"), T("待处理", "Pending"), T("已完成", "Completed"), T("状态待确认", "Unknown status")]);
        filter.SelectedIndex = 0;
        filter.Margin = new Padding(0, 6, 10, 0);
        filter.AccessibleName = T("按作业状态筛选", "Filter by assignment status");
        summary.Margin = new Padding(9, 10, 0, 0);
        tools.Controls.AddRange([filter, refresh, official, dashboard, summary]);
        shell.Controls.Add(tools, 0, 1);

        ConfigureGrid();
        body.Controls.Add(grid);
        body.Controls.Add(web);
        shell.Controls.Add(body, 0, 2);
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1,
            Margin = Padding.Empty, Padding = new Padding(0, 5, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        detail.Margin = new Padding(0, 0, 8, 0);
        footer.Controls.Add(detail, 0, 0);
        var settings = MakeButton(T("⚙ 设置", "⚙ Settings"));
        settings.AccessibleName = T("设置", "Settings");
        settings.Margin = Padding.Empty;
        settings.Click += (_, _) =>
        {
            using var dialog = new SettingsDialog(SendTestNotification);
            dialog.ShowDialog(this);
        };
        footer.Controls.Add(settings, 1, 0);
        shell.Controls.Add(footer, 0, 3);
        Controls.Add(shell);
        SetStatus(T("正在检查登录状态", "Checking sign-in"), T("应用开启时每 5 分钟刷新一次。", "Refreshes every 5 minutes while the app is running."));
        FitAccountHeader();

        refresh.Enabled = official.Enabled = dashboard.Enabled = accountManager.Enabled = false;
        accountManager.Click += async (_, _) => await ManageAccounts();
        refresh.Click += (_, _) => RefreshNow();
        official.Click += (_, _) => OpenOfficial();
        dashboard.Click += (_, _) => { showOfficial = false; SetBrowserVisible(false); };
        filter.SelectedIndexChanged += (_, _) => RenderRows();
        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.ColumnIndex == HomeworkColumn)
                RestoreDefaultSort();
            else if (e.ColumnIndex is StatusColumn or DeadlineColumn or CountdownColumn)
                ChangeSort(e.ColumnIndex);
        };
        grid.CellContentClick += (_, e) =>
        {
            if (e.ColumnIndex == DetailsColumn)
                OpenHomework(e.RowIndex);
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && OpenHomework(grid.CurrentCell?.RowIndex ?? -1))
                e.SuppressKeyPress = true;
        };
        refreshTimer.Tick += (_, _) =>
        {
            if (!accountOperation && !busy && !waitingForLogin && !showOfficial)
                RefreshNow();
        };
        clock.Tick += (_, _) => UpdateCountdowns();
        trayLifetime = new TrayLifetime(this, Program.WindowIcon);
        reminders = new ReminderEngine((title, message) => NotificationService.Send(title, message, trayLifetime.ShowReminder));
        Shown += async (_, _) =>
        {
            StartupIntegration.Prompt(this);
            if (IsDisposed) return;
            if (startHidden) { WindowState = FormWindowState.Minimized; }
            _ = CheckForUpdatesOnStartup();
            reminderTimer.Start();
            await InitializeBrowser();
        };
        reminderTimer.Tick += async (_, _) => await reminders.Check(DateTimeOffset.UtcNow,
            AppPreferences.Current.RemindersEnabled, AppPreferences.Current.ReminderMinutes);
        FormClosed += (_, _) =>
        {
            startupUpdateCancellation.Cancel();
            foreach (var detailWindow in openDetails.Values.ToArray())
                detailWindow.Close();
            foreach (var check in accountChecks.Values) check.Cancel.Cancel();
            clock.Dispose();
            refreshTimer.Dispose();
            reminderTimer.Dispose();
        };
    }

    private async Task CheckForUpdatesOnStartup()
    {
        if (!AppPreferences.Current.AutoCheckUpdates) return;
        try
        {
            var update = await UpdateService.Check(UpdateService.LoadSource(), startupUpdateCancellation.Token);
            if (IsDisposed || startupUpdateCancellation.IsCancellationRequested ||
                !AppPreferences.Current.AutoCheckUpdates || !update.HasUpdate) return;
            using var prompt = new UpdatePrompt(update);
            if (prompt.ShowDialog(this) == DialogResult.Yes && !UpdateService.OpenReleasePage(update.Source))
                MessageBox.Show(this, T("无法打开系统浏览器，请在设置中打开发行页重试。", "Could not open the browser. Open the release page from Settings."), T("下载更新", "Download update"));
        }
        catch (OperationCanceledException) when (startupUpdateCancellation.IsCancellationRequested) { }
    }

    internal void ShowDashboard()
    {
        trayLifetime.ShowMainWindow();
    }

    private Task<NotificationResult> SendTestNotification() => NotificationService.SendTest(trayLifetime.ShowTestReminder);

    private async Task InitializeBrowser()
    {
        try
        {
            var browserDirectory = Path.Combine(AccountPreferences.DataDirectory, "Browser");
            browserEnvironment = await CoreWebView2Environment.CreateAsync(userDataFolder: browserDirectory);
            if (IsDisposed) return;
            if (accounts.ActiveProfile is { } activeProfile)
                accountViews.Add(activeProfile, web);
            await ActivateAccount();
            if (IsDisposed) return;
            clock.Start();
            refreshTimer.Start();
            accountManager.Enabled = true;
            _ = CheckInactiveAccounts();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or WebView2RuntimeNotFoundException
            or DllNotFoundException or BadImageFormatException)
        {
            StartupDiagnostics.Write("浏览器初始化失败：" + ex);
            Fail(T("无法启动内置网页。请确认电脑可用的 Microsoft Edge WebView2 运行时已安装。", "Could not open the embedded browser. Check that Microsoft Edge WebView2 Runtime is installed."));
        }
    }

    private async Task ActivateAccount()
    {
        navigationVersion++;
        navigationId = 0;
        busy = waitingForLogin = showOfficial = false;
        tasks = [];
        lastSync = null;
        filter.SelectedIndex = 0;
        RenderRows();
        SetBrowserVisible(false);
        UpdateActiveAccount();
        SetStatus(T("正在检查登录状态", "Checking sign-in"), T("正在连接当前账号…", "Connecting to the current account…"));
        official.Text = T("学习通网页", "Chaoxing website");
        official.Enabled = refresh.Enabled = false;

        if (accounts.Active is not { } account)
        {
            SetStatus(T("暂无账号", "No account"), T("点击右上角「账号管理」，然后选择「添加账号」。", "Open Accounts in the upper right and select Add account."));
            return;
        }
        if (!accountViews.TryGetValue(account.Profile, out var view))
        {
            view = CreateBrowserView();
            body.Controls.Add(view);
            accountViews.Add(account.Profile, view);
        }
        web = view;
        if (view.CoreWebView2 is null)
        {
            await view.EnsureCoreWebView2Async(browserEnvironment, ProfileOptions(browserEnvironment!, account.Profile));
            if (IsDisposed) return;
            var core = view.CoreWebView2 ?? throw new InvalidOperationException("The account browser did not initialize.");
            ConfigureBrowser(core);
            await HomeworkPaste.Attach(view, core, message => { if (!IsDisposed) detail.Text = message; });
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (ReferenceEquals(web, view) && showOfficial && IsTrusted(e.Uri))
                    core.Navigate(e.Uri);
            };
            core.NavigationStarting += (_, e) =>
            {
                if (!IsTrusted(e.Uri))
                {
                    e.Cancel = true;
                    if (ReferenceEquals(web, view))
                        SetStatus(T("网页需要打开外部站点", "This page opens an external site"), T("应用内支持超星官网登录与作业页面。", "The app supports official Chaoxing sign-in and assignment pages."));
                    return;
                }
                if (!ReferenceEquals(web, view)) return;
                if (navigationId != e.NavigationId)
                {
                    navigationId = e.NavigationId;
                    navigationVersion++;
                    if (busy) _ = WatchTimeout(navigationVersion);
                }
            };
            core.NavigationCompleted += async (_, e) =>
            {
                if (!ReferenceEquals(web, view) || e.NavigationId != navigationId) return;
                int version = navigationVersion;
                try { await InspectNavigation(e, version); }
                catch (Exception ex) when (ex is COMException or InvalidOperationException or JsonException or TimeoutException)
                {
                    if (!IsDisposed && version == navigationVersion)
                        Fail(T("无法读取学习通网页，请稍后刷新。", "Could not read the Chaoxing page. Try refreshing."));
                }
            };
            core.ProcessFailed += (_, _) =>
            {
                if (ReferenceEquals(web, view))
                    Fail(T("网页组件遇到问题，请重新打开应用。", "The embedded browser encountered a problem. Reopen the app."));
            };
        }
        official.Enabled = refresh.Enabled = true;
        RefreshNow();
    }

    private async Task ManageAccounts()
    {
        accountOperation = true;
        accountManager.Enabled = false;
        try
        {
            using var dialog = new AccountManager(accounts, accountReports,
                (account, owner) => { ConfigureAutoLogin(account, owner); return accounts; },
                SignOutFromManager);
            accountDialog = dialog;
            var dialogResult = dialog.ShowDialog(this);
            accountDialog = null;
            if (dialogResult != DialogResult.OK || dialog.Selection is not { } selection) return;
            var next = new AccountPreferences(
                selection.Action == AccountManager.Command.Add ? [.. accounts.Accounts, selection.Account] : accounts.Accounts,
                selection.Account.Profile);
            next.Save();
            accounts = next;
            await ActivateAccount();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            if (!IsDisposed)
                MessageBox.Show(this, T("账号操作未能完成，请重试。", "Could not complete the account action. Try again."), T("学习通账号管理", "Chaoxing accounts"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            accountDialog = null;
            accountOperation = false;
            if (!IsDisposed) accountManager.Enabled = true;
        }
    }

    private void ConfigureAutoLogin(StudyAccount account, IWin32Window owner)
    {
        using var dialog = new CredentialDialog(account);
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        if (dialog.DisableAutoLogin)
        {
            SavedCredential.Remove(account.Profile);
            autoLoginAttempts.Remove(account.Profile);
            if (accountReports.GetValueOrDefault(account.Profile)?.Login == AccountLogin.NeedsUser)
                SetAccountReport(account, new(AccountLogin.SignedOut));
            return;
        }
        if (dialog.Credential is not { } credential) return;
        credential.Save(account.Profile);
        autoLoginAttempts.Remove(account.Profile);
        if (accounts.ActiveProfile == account.Profile)
        {
            if (waitingForLogin || accountReports.GetValueOrDefault(account.Profile)?.Login == AccountLogin.SignedOut)
                RefreshNow();
        }
        else if (accountReports.GetValueOrDefault(account.Profile)?.Login != AccountLogin.SignedIn)
        {
            _ = CheckAccount(account, false);
        }
    }

    private async Task<AccountPreferences> SignOutFromManager(StudyAccount account)
    {
        signingOutProfile = account.Profile;
        try
        {
            await SignOut(account);
            return accounts;
        }
        finally { signingOutProfile = null; }
    }

    private async Task SignOut(StudyAccount account)
    {
        if (accountChecks.TryGetValue(account.Profile, out var check))
        {
            check.Cancel.Cancel();
            await check.Task;
        }
        SavedCredential.Remove(account.Profile);
        reminders.Remove(account.Profile);
        autoLoginAttempts.Remove(account.Profile);
        foreach (var detailWindow in openDetails.Where(pair => pair.Key.Profile == account.Profile).Select(pair => pair.Value).ToArray())
            detailWindow.Close();

        bool isActive = account.Profile == accounts.ActiveProfile;
        if (isActive)
        {
            navigationVersion++;
            navigationId = 0;
            SetBrowserVisible(false);
            tasks = [];
            lastSync = null;
            RenderRows();
            official.Enabled = refresh.Enabled = false;
            SetStatus(T("正在退出登录", "Signing out"), T("正在清除当前账号的本地会话…", "Clearing the current account’s local session…"));
        }
        if (accountViews.Remove(account.Profile, out var previousView))
        {
            if (isActive) web = CreateBrowserView();
            body.Controls.Remove(previousView);
            previousView.Dispose();
        }

        try
        {
            using var cleaner = CreateBrowserView();
            body.Controls.Add(cleaner);
            await cleaner.EnsureCoreWebView2Async(browserEnvironment, ProfileOptions(browserEnvironment!, account.Profile));
            if (IsDisposed) return;
            await cleaner.CoreWebView2.Profile.ClearBrowsingDataAsync(
                CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage);
            var remaining = accounts.Accounts.Where(entry => entry.Profile != account.Profile).ToArray();
            var next = new AccountPreferences(remaining, isActive ? remaining.FirstOrDefault()?.Profile : accounts.ActiveProfile);
            next.Save();
            accounts = next;
            verifiedAccounts.Remove(account.Profile);
            accountReports.Remove(account.Profile);
        }
        finally
        {
            if (isActive && !IsDisposed)
            {
                await ActivateAccount();
            }
        }
    }

    private void UpdateActiveAccount()
    {
        activeAccount.Text = accounts.Active is { } account ? account.Label : T("尚未添加账号", "No account added");
    }

    private async Task CheckInactiveAccounts()
    {
        foreach (var account in accounts.Accounts)
        {
            if (IsDisposed) return;
            if (account.Profile != accounts.ActiveProfile)
                await CheckAccount(account, false);
        }
    }

    private Task CheckAccount(StudyAccount account, bool knownSignedIn)
    {
        if (account.Profile == signingOutProfile) return Task.CompletedTask;
        if (accountChecks.TryGetValue(account.Profile, out var existing)) return existing.Task;
        if (!accounts.Accounts.Any(entry => entry.Profile == account.Profile)) return Task.CompletedTask;
        var cancellation = new CancellationTokenSource();
        var task = ReadAccount(account, knownSignedIn, cancellation);
        accountChecks.Add(account.Profile, (cancellation, task));
        return task;
    }

    private async Task ReadAccount(StudyAccount account, bool knownSignedIn, CancellationTokenSource cancellation)
    {
        await Task.Yield();
        try
        {
            if (IsDisposed || browserEnvironment is null) return;
            using var probe = CreateBrowserView();
            body.Controls.Add(probe);
            AccountReport report;
            bool backgroundRestored = false;
            try
            {
                report = await AccountProbe.Read(probe, browserEnvironment, account.Profile, knownSignedIn, cancellation.Token,
                    async (core, token) =>
                    {
                        if (account.Profile == accounts.ActiveProfile) return AutomaticLoginResult.Skipped;
                        var result = await TryAutoLogin(account, core, token);
                        backgroundRestored = result == AutomaticLoginResult.Continuing;
                        return result;
                    });
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or TimeoutException or JsonException)
            {
                report = new(knownSignedIn ? AccountLogin.SignedIn : AccountLogin.Unavailable);
            }
            if (!IsDisposed && !cancellation.IsCancellationRequested &&
                accounts.Accounts.FirstOrDefault(entry => entry.Profile == account.Profile) is { } current)
            {
                if (backgroundRestored && report.Login == AccountLogin.SignedIn &&
                    accounts.ActiveProfile == account.Profile && waitingForLogin)
                    RefreshNow();
                else if (accounts.ActiveProfile == account.Profile && waitingForLogin && report.Login != AccountLogin.NeedsUser)
                    report = new(AccountLogin.SignedOut);
                else if (knownSignedIn && report.Login != AccountLogin.SignedIn && accounts.ActiveProfile == account.Profile &&
                         statusIsSignedIn)
                    report = new(AccountLogin.SignedIn);
                var identified = current with
                {
                    FullName = report.FullName ?? current.FullName,
                    MaskedPhone = report.MaskedPhone ?? current.MaskedPhone
                };
                if (identified != current)
                {
                    accounts = accounts with { Accounts = accounts.Accounts.Select(entry => entry.Profile == account.Profile ? identified : entry).ToArray() };
                    try { accounts.Save(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                SetAccountReport(identified, report);
                if (report.Login == AccountLogin.SignedIn) autoLoginAttempts.Remove(account.Profile);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            accountChecks.Remove(account.Profile);
            cancellation.Dispose();
        }
    }

    private async Task<AutomaticLoginResult> TryAutoLogin(StudyAccount account, CoreWebView2 browser,
        CancellationToken cancellationToken, Action? onStarting = null)
    {
        if (signingOutProfile == account.Profile) return AutomaticLoginResult.Skipped;
        if (autoLoginAttempts.Contains(account.Profile)) return AutomaticLoginResult.NeedsUser;
        SavedCredential? credential;
        try { credential = SavedCredential.Read(account.Profile); }
        catch (Win32Exception) { return AutomaticLoginResult.NeedsUser; }
        if (credential is null) return AutomaticLoginResult.Skipped;
        autoLoginAttempts.Add(account.Profile);
        onStarting?.Invoke();
        return await AutomaticSignIn.Run(browser, credential, cancellationToken);
    }

    private void SetAccountReport(StudyAccount account, AccountReport report)
    {
        accountReports[account.Profile] = report;
        bool isActive = accounts.ActiveProfile == account.Profile;
        accountDialog?.SetStatus(account, isActive, report);
        if (isActive)
        {
            UpdateActiveAccount();
            if (report.Login == AccountLogin.SignedIn && statusIsSignedIn)
                status.Text = report.Status;
        }
    }

    private void RefreshNow()
    {
        if (accounts.Active is null || web.CoreWebView2 is null || busy) return;
        waitingForLogin = false;
        showOfficial = false;
        alternateTried = false;
        SetBrowserVisible(false);
        busy = true;
        refresh.Enabled = false;
        SetStatus(T("正在检查登录与作业", "Checking sign-in and assignments"), T("正在连接学习通…", "Connecting to Chaoxing…"));
        web.CoreWebView2.Navigate(WorkUrl);
    }

    private async Task WatchTimeout(int version)
    {
        await Task.Delay(TimeSpan.FromSeconds(35));
        if (IsDisposed || !busy || version != navigationVersion) return;
        navigationVersion++;
        web.CoreWebView2.Stop();
        Fail(T("同步超时，请稍后刷新。", "Sync timed out. Try refreshing."));
    }

    private void OpenOfficial()
    {
        if (web.CoreWebView2 is null || busy) return;
        showOfficial = true;
        SetBrowserVisible(true);
        if (!waitingForLogin)
            web.CoreWebView2.Navigate(WorkUrl);
    }

    private bool OpenHomework(int rowIndex)
    {
        if (accounts.Active is not { } account || rowIndex < 0 || rowIndex >= grid.RowCount ||
            grid.Rows[rowIndex].Tag is not Homework { Url: { } url } homework ||
            !IsTrusted(url) || web.CoreWebView2 is not { } core)
            return false;

        var key = (account.Profile, url);
        if (openDetails.TryGetValue(key, out var details))
        {
            if (details.WindowState == FormWindowState.Minimized)
                details.WindowState = FormWindowState.Normal;
            details.Activate();
        }
        else
        {
            details = new HomeworkDetails(core.Environment, account, homework.Title, url);
            openDetails.Add(key, details);
            details.FormClosed += (_, _) => openDetails.Remove(key);
            details.Show();
        }
        return true;
    }

    private async Task InspectNavigation(CoreWebView2NavigationCompletedEventArgs result, int version)
    {
        if (accounts.Active is not { } account) return;
        var core = web.CoreWebView2;
        if (!result.IsSuccess || result.HttpStatusCode >= 400)
        {
            if (result.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled || busy)
                Fail(T("学习通页面加载失败，请检查网络后刷新。", "Could not load the Chaoxing page. Check your connection and refresh."));
            return;
        }

        string url = core.Source;
        if (IsLogin(url))
        {
            await core.ExecuteScriptAsync(ReadScript("Login.js"));
            if (version != navigationVersion || IsDisposed) return;
            waitingForLogin = true;
            busy = false;
            official.Text = T("登录学习通", "Sign in to Chaoxing");
            refresh.Enabled = true;
            showOfficial = true;
            SetBrowserVisible(true);
            tasks = [];
            lastSync = null;
            RenderRows();
            SetAccountReport(account, new(AccountLogin.SignedOut));
            SetStatus(verifiedAccounts.Contains(account.Profile) ? T("登录已失效，请重新登录", "Session expired. Sign in again.") : T("需要登录", "Sign-in required"),
                T("请在下方手动登录。勾选「下次自动登录」可在有效期内保留登录。", "Sign in below. The website’s stay-signed-in option keeps the session until it expires."));
            var auto = await TryAutoLogin(account, core, CancellationToken.None,
                () => SetStatus(T("正在自动登录", "Signing in automatically"), T("正在通过超星官方登录页尝试重新登录…", "Signing in again through the official Chaoxing page…")));
            if (auto == AutomaticLoginResult.NeedsUser && !IsDisposed && navigationVersion == version)
            {
                SetAccountReport(account, new(AccountLogin.NeedsUser));
                SetStatus(T("请在网页完成登录", "Complete sign-in on the website"), T("请查看超星提示，完成验证或核对账号密码。", "Follow the Chaoxing prompt to verify your account or check your credentials."));
            }
            return;
        }

        if (!IsWorkList(url))
        {
            if (waitingForLogin && IsSpace(url))
            {
                busy = true;
                refresh.Enabled = false;
                core.Navigate(WorkUrl);
            }
            else if (waitingForLogin && IsTrusted(url))
            {
                SetAccountReport(account, new(AccountLogin.NeedsUser));
                SetStatus(T("请在网页完成登录", "Complete sign-in on the website"), T("请在下方完成学习通要求的验证。", "Complete the verification requested below."));
            }
            else if (busy)
            {
                showOfficial = true;
                SetBrowserVisible(true);
                Fail(T("学习通跳转到了其他页面。请在网页完成提示后刷新。", "Chaoxing opened a different page. Follow its instructions, then refresh."));
            }
            return;
        }

        bool fromLogin = waitingForLogin;
        waitingForLogin = false;
        busy = true;
        refresh.Enabled = false;
        var script = ReadScript("Homework.js");
        PageRead? page = null;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string json = await core.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(7));
            if (version != navigationVersion || IsDisposed) return;
            page = JsonSerializer.Deserialize<PageRead>(json);
            if (page is { Kind: "ready" or "empty" or "verification" or "login" }) break;
            await Task.Delay(550);
            if (version != navigationVersion || IsDisposed) return;
        }

        busy = false;
        refresh.Enabled = true;
        if (page is { Kind: "ready" or "empty" })
        {
            bool firstConfirmedLogin = verifiedAccounts.Add(account.Profile);
            autoLoginAttempts.Remove(account.Profile);
            bool needsAccountCheck = fromLogin || firstConfirmedLogin ||
                accountReports.GetValueOrDefault(account.Profile)?.Login != AccountLogin.SignedIn;
            official.Text = T("学习通网页", "Chaoxing website");
            tasks = page.Rows;
            reminders.Replace(account.Profile, tasks.Where(t => t.Category == "pending" && !t.Closed && t.State != "overdue" && t.Deadline is not null)
                .Select(t => new ReminderAssignment(ReminderAssignment.MakeKey(account.Profile, t.Title, t.Course, t.Url),
                    t.Title, t.Course, account.Label, t.Deadline!.Value, t.Estimated)).ToArray());
            _ = reminders.Check(DateTimeOffset.UtcNow, AppPreferences.Current.RemindersEnabled, AppPreferences.Current.ReminderMinutes);
            lastSync = DateTimeOffset.Now;
            if (fromLogin) showOfficial = false;
            SetBrowserVisible(showOfficial);
            RenderRows();
            var report = accountReports.GetValueOrDefault(account.Profile);
            SetStatus(report?.Login == AccountLogin.SignedIn ? report.Status : T("已登录", "Signed in"), Footer(tasks.Count == 0 ? T("学习通显示暂无作业。", "Chaoxing shows no assignments.") :
                page.Partial ? T("作业列表可能还有后续页，可在学习通网页查看。", "More assignments may be available on the Chaoxing website.") : T("点击「查看详情」打开作业。应用每 5 分钟同步一次。", "Select Details to open an assignment. The app syncs every 5 minutes.")), signedIn: true);
            if (needsAccountCheck) _ = CheckAccount(account, true);
            return;
        }

        if (page?.Kind == "login")
        {
            core.Navigate("https://passport2.chaoxing.com/login?refer=" + Uri.EscapeDataString(WorkUrl));
            return;
        }
        if (page?.Kind != "verification" && (fromLogin || !showOfficial) && !alternateTried)
        {
            alternateTried = true;
            waitingForLogin = fromLogin;
            busy = true;
            refresh.Enabled = false;
            core.Navigate(AlternateWorkUrl);
            return;
        }
        showOfficial = true;
        SetBrowserVisible(true);
        Fail(page?.Kind == "verification"
            ? T("请在下方完成学习通验证，然后点击「立即刷新」。", "Complete verification below, then select Refresh now.")
            : T("暂时无法识别作业列表。可在下方查看学习通原页。", "Could not recognize the assignment list. You can view the original page below."));
    }

    private static WebView2 CreateBrowserView() =>
        new() { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Color.White };

    internal static CoreWebView2ControllerOptions ProfileOptions(CoreWebView2Environment environment, string profile)
    {
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = profile;
        options.IsInPrivateModeEnabled = false;
        return options;
    }

    internal static void ConfigureBrowser(CoreWebView2 core)
    {
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
    }

    internal static bool IsTrusted(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        (uri.Host == "chaoxing.com" || uri.Host.EndsWith(".chaoxing.com", StringComparison.OrdinalIgnoreCase));

    internal static bool IsLogin(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Host == "passport2.chaoxing.com" &&
        (uri.AbsolutePath.Contains("login", StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.Contains("unit", StringComparison.OrdinalIgnoreCase)) &&
        !IsVerificationPage(url);

    private static bool IsVerificationPage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.AbsolutePath.Contains("captcha", StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.Contains("verify", StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.Contains("antispider", StringComparison.OrdinalIgnoreCase));

    internal static bool IsSpace(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Host is "i.chaoxing.com" or "i.mooc.chaoxing.com" or "www.chaoxing.com");

    internal static bool IsWorkList(string url) =>
        IsTrusted(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.AbsolutePath.EndsWith("/work/all-task", StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.EndsWith("/work/stu-work", StringComparison.OrdinalIgnoreCase));

    internal static string ReadScript(string name)
    {
        using var stream = typeof(Form1).Assembly.GetManifestResourceStream($"StudyTasks.{name}")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Fail(string message)
    {
        busy = false;
        refresh.Enabled = web.CoreWebView2 is not null;
        SetStatus(T("暂时无法确认登录状态", "Could not verify sign-in"), Footer(message));
    }

    private string Footer(string message) => lastSync is { } sync ? T($"上次同步 {sync:HH:mm}   ·   {message}", $"Last synced at {sync:HH:mm}   ·   {message}") : message;

    private void SetStatus(string title, string message, bool signedIn = false)
    {
        statusIsSignedIn = signedIn;
        status.Text = title;
        detail.Text = message;
    }

    private void SetBrowserVisible(bool visible)
    {
        web.Visible = visible;
        grid.Visible = !visible;
        filter.Enabled = !visible;
        dashboard.Enabled = visible;
        if (visible) web.BringToFront();
    }

    private void ConfigureGrid()
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = Color.FromArgb(227, 235, 241);
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeight = 41;
        grid.RowTemplate.Height = 38;
        grid.RowHeadersVisible = false;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.DefaultCellStyle = new DataGridViewCellStyle { ForeColor = Ink, Padding = new Padding(7, 0, 4, 0) };
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedCells.Count > 0) grid.ClearSelection();
        };
        grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.CellStyle is not { } style || e.Graphics is not { } graphics) return;
            bool hovered = e.RowIndex == hoveredRow;
            bool current = grid.CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex);
            if (!hovered && !current && e.ColumnIndex != DetailsColumn) return;

            var originalBackground = style.BackColor;
            if (hovered) style.BackColor = HoverBackground;
            if (e.ColumnIndex == DetailsColumn)
            {
                e.Paint(e.ClipBounds, e.PaintParts & ~(DataGridViewPaintParts.Focus |
                    DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.ContentBackground));
                var padding = style.Padding;
                var bounds = new RectangleF(e.CellBounds.Left + padding.Left, e.CellBounds.Top + padding.Top,
                    e.CellBounds.Width - padding.Horizontal - 1, e.CellBounds.Height - padding.Vertical - 1);
                using var shape = ThemedButton.Rounded(bounds, 5f * DeviceDpi / 96f);
                var previousSmoothing = graphics.SmoothingMode;
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var fill = new SolidBrush(hovered ? Color.FromArgb(240, 247, 249) : Color.White);
                using var border = new Pen(Color.FromArgb(218, 227, 234));
                graphics.FillPath(fill, shape);
                graphics.DrawPath(border, shape);
                graphics.SmoothingMode = previousSmoothing;
                TextRenderer.DrawText(graphics, Convert.ToString(e.FormattedValue), style.Font ?? grid.Font,
                    Rectangle.Round(bounds), Accent, TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            else e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.Focus);
            style.BackColor = originalBackground;
            e.Handled = true;
        };
        grid.MouseMove += (_, e) => SetHoveredRow(grid.HitTest(e.X, e.Y).RowIndex);
        grid.MouseLeave += (_, _) => SetHoveredRow(-1);
        grid.Scroll += (_, _) => RefreshHoveredRow();
        grid.VisibleChanged += (_, _) => RefreshHoveredRow();
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(229, 240, 247), ForeColor = Ink, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(7, 0, 4, 0) };
        string[] titles = [T("作业", "Assignment"), T("课程", "Course"), T("提交状态", "Status"), T("截止时间（北京）", "Due (Beijing)"), T("距离截止", "Time left")];
        float[] weights = [25, 19, 15, 25, 16];
        int[] minimumWidths = [126, 115, 120, 190, 112];
        for (int i = 0; i < titles.Length; i++)
        {
            bool sortable = i is StatusColumn or DeadlineColumn or CountdownColumn;
            var column = new DataGridViewTextBoxColumn
            {
                HeaderText = titles[i], FillWeight = weights[i], MinimumWidth = minimumWidths[i],
                SortMode = sortable ? DataGridViewColumnSortMode.Programmatic : DataGridViewColumnSortMode.NotSortable
            };
            if (sortable) column.HeaderCell.ToolTipText = T("点击表头切换升序和降序", "Click the header to change sort direction");
            else if (i == HomeworkColumn) column.HeaderCell.ToolTipText = T("点击恢复默认排序", "Click to restore the default sort");
            grid.Columns.Add(column);
        }

        var details = new DataGridViewButtonColumn
        {
            HeaderText = T("操作", "Action"),
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Width = English ? 100 : 116,
            FlatStyle = FlatStyle.Flat,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Alignment = DataGridViewContentAlignment.MiddleCenter,
                Padding = new Padding(9, 5, 9, 5),
                ForeColor = Accent,
                SelectionForeColor = Accent
            }
        };
        details.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        details.HeaderCell.Style.Padding = Padding.Empty;
        grid.Columns.Add(details);
    }

    private void RefreshHoveredRow()
    {
        if (!grid.Visible)
        {
            SetHoveredRow(-1);
            return;
        }
        var pointer = grid.PointToClient(Cursor.Position);
        SetHoveredRow(grid.ClientRectangle.Contains(pointer)
            ? grid.HitTest(pointer.X, pointer.Y).RowIndex : -1);
    }

    private void SetHoveredRow(int rowIndex)
    {
        if (hoveredRow == rowIndex) return;
        int previous = hoveredRow;
        hoveredRow = rowIndex;
        if (previous >= 0 && previous < grid.RowCount)
            grid.InvalidateRow(previous);
        if (hoveredRow >= 0 && hoveredRow < grid.RowCount)
            grid.InvalidateRow(hoveredRow);
    }

    private void ChangeSort(int column)
    {
        if (sortColumn >= 0 && sortColumn != column)
            grid.Columns[sortColumn].HeaderCell.SortGlyphDirection = SortOrder.None;
        sortDescending = sortColumn == column && !sortDescending;
        sortColumn = column;
        grid.Columns[column].HeaderCell.SortGlyphDirection = sortDescending ? SortOrder.Descending : SortOrder.Ascending;
        RenderRows();
        if (grid.RowCount > 0) grid.FirstDisplayedScrollingRowIndex = 0;
    }

    private void RestoreDefaultSort()
    {
        if (sortColumn < 0) return;
        grid.Columns[sortColumn].HeaderCell.SortGlyphDirection = SortOrder.None;
        sortColumn = -1;
        sortDescending = false;
        RenderRows();
        if (grid.RowCount > 0) grid.FirstDisplayedScrollingRowIndex = 0;
    }

    private IEnumerable<Homework> SortRows(IEnumerable<Homework> selected, DateTimeOffset now)
    {
        if (sortColumn == StatusColumn)
            return selected.OrderBy(task => StatusRank(task, now)).ThenBy(task => task.Deadline ?? DateTimeOffset.MaxValue);

        if (sortColumn is DeadlineColumn or CountdownColumn)
        {
            var datedFirst = selected.OrderBy(task => task.Deadline is null);
            return sortDescending ? datedFirst.ThenByDescending(task => task.Deadline) : datedFirst.ThenBy(task => task.Deadline);
        }

        return selected.OrderBy(task => task.Category == "pending" && !task.IsExpired(now) ? 0 : task.Category == "unknown" ? 1 : 2)
            .ThenBy(task => task.Deadline ?? DateTimeOffset.MaxValue);
    }

    private int StatusRank(Homework task, DateTimeOffset now)
    {
        int rank = task.Category switch
        {
            "pending" => task.IsExpired(now) ? 1 : 0,
            "done" when task.State == "review" => 2,
            "done" => 3,
            _ => 4
        };
        return sortDescending && rank < 4 ? 3 - rank : rank;
    }

    private void RenderRows()
    {
        var now = DateTimeOffset.UtcNow;
        int first = grid.FirstDisplayedScrollingRowIndex;
        SetHoveredRow(-1);
        grid.Rows.Clear();
        var pendingTasks = tasks.Where(t => t.Category == "pending" && !t.IsExpired(now)).ToArray();
        nextPendingDeadline = pendingTasks.Min(t => t.Deadline);
        int overdue = tasks.Count(t => t.Category == "pending" && t.IsExpired(now));
        int completed = tasks.Count(t => t.Category == "done");
        int unknown = tasks.Count - pendingTasks.Length - overdue - completed;
        summary.Text = lastSync is null ? "" : T($"待处理 {pendingTasks.Length}  ·  已完成 {completed}", $"Pending {pendingTasks.Length}  ·  Completed {completed}")
            + (overdue == 0 ? "" : T($"  ·  截止未交 {overdue}", $"  ·  Overdue {overdue}")) + (unknown == 0 ? "" : T($"  ·  待确认 {unknown}", $"  ·  Unknown {unknown}"));
        IEnumerable<Homework> selected = filter.SelectedIndex switch
        {
            1 => pendingTasks,
            2 => tasks.Where(t => t.Category == "done"),
            3 => tasks.Where(t => t.Category == "unknown"),
            _ => tasks
        };
        foreach (var item in SortRows(selected, now))
        {
            string deadline = item.Deadline is { } end
                ? (item.Estimated ? T("约 ", "≈ ") : "") + end.ToOffset(TimeSpan.FromHours(8))
                    .ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : "—";
            string displayStatus = item.State switch
            {
                "overdue" => T("已截止，未提交", "Overdue · not submitted"),
                "pending" when item.IsExpired(now) => T("已截止，未提交", "Overdue · not submitted"),
                "pending" => T("未提交", "Not submitted"),
                "draft" => T("草稿", "Draft"),
                "redo" => T("待重做", "Redo required"),
                "review" => T("待批阅", "Awaiting review"),
                "submitted" => T("已提交", "Submitted"),
                "completed" => T("已完成", "Completed"),
                "graded" => T("已批阅", "Graded"),
                _ => item.Status.Length == 0 ? T("状态待确认", "Unknown status") : item.Status
            };
            int index = grid.Rows.Add(item.Title, item.Course, displayStatus, deadline, "", T("查看详情", "Details"));
            var row = grid.Rows[index];
            row.Tag = item;
            row.Cells[StatusColumn].Style.ForeColor = item.Category == "pending" ? Color.FromArgb(140, 71, 15) : Accent;
            if (item.Url is null)
                row.Cells[DetailsColumn] = new DataGridViewTextBoxCell { Value = "—" };
        }
        if (first >= 0 && first < grid.RowCount) grid.FirstDisplayedScrollingRowIndex = first;
        RefreshHoveredRow();
        UpdateCountdowns(now);
    }

    private void UpdateCountdowns()
    {
        var now = DateTimeOffset.UtcNow;
        if (nextPendingDeadline <= now)
            RenderRows();
        else
            UpdateCountdowns(now);
    }

    private void UpdateCountdowns(DateTimeOffset now)
    {
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Tag is not Homework task) continue;
            bool expired = task.IsExpired(now);
            string? text = expired ? T("已截止", "Closed") : task.Timing;
            if (task.Deadline is { } deadline && !expired)
            {
                var delta = deadline - now;
                text = delta.TotalDays >= 1 ? T($"{delta.Days}天 {delta.Hours}时 {delta.Minutes}分", $"{delta.Days}d {delta.Hours}h {delta.Minutes}m") :
                    delta.TotalHours >= 1 ? T($"{delta.Hours} 小时 {delta.Minutes} 分", $"{delta.Hours}h {delta.Minutes}m") :
                    T($"{delta.Minutes} 分 {delta.Seconds} 秒", $"{delta.Minutes}m {delta.Seconds}s");
                row.Cells[CountdownColumn].Style.ForeColor = task.Category == "pending" && delta.TotalHours < 24
                    ? Color.FromArgb(165, 48, 33) : Muted;
            }
            if (!Equals(row.Cells[CountdownColumn].Value, text)) row.Cells[CountdownColumn].Value = text;
        }
    }

    internal static Button MakeButton(string title, bool primary = false)
    {
        var button = new ThemedButton
        {
            Text = title, AutoSize = true, Height = 32, Margin = new Padding(0, 2, 9, 0),
            FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
            BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink,
            Padding = new Padding(6, 0, 6, 0)
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(187, 209, 221);
        return button;
    }

    private sealed record PageRead(string Kind, Homework[] Rows, bool Partial);

    private sealed class HomeworkGrid : DataGridView
    {
        internal HomeworkGrid() => DoubleBuffered = true;
    }

    private sealed record Homework(string Title, string Course, string Status, string Category, string? Url,
        DateTimeOffset? Deadline, bool Estimated, string? Timing, string? State, bool Closed)
    {
        internal bool IsExpired(DateTimeOffset now)
        {
            return Closed || State == "overdue" || Deadline is { } deadline && deadline <= now;
        }
    }
}

