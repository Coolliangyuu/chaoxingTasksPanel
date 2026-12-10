using static StudyTasks.UiText;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Web;

namespace StudyTasks;

internal sealed class HomeworkDetails : Form
{
    private const string DesktopList = "https://mooc1-api.chaoxing.com/mooc-ans/mooc2/work/all-task";
    private static readonly SemaphoreSlim downloadPrompt = new(1);
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly Label title = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 23, ForeColor = Color.FromArgb(84, 103, 122) };
    private readonly CoreWebView2Environment environment;
    private readonly string profile;
    private readonly bool isAttachmentPreview;
    private readonly string? requestedUrl;
    private readonly string? desktopSearch;
    private readonly string? workId;
    private readonly string? courseId;
    private readonly string? classId;
    private ulong navigationId;
    private bool hasPreviewPage;

    internal HomeworkDetails(CoreWebView2Environment environment, StudyAccount account, string homeworkTitle, string url)
        : this(environment, account.Profile, homeworkTitle, false)
    {
        Text = T($"作业详情 · {homeworkTitle} · {account.Name}", $"Assignment details · {homeworkTitle} · {account.Name}");
        requestedUrl = url;
        status.Text = T("正在打开学习通作业…", "Opening Chaoxing assignment…");
        var entry = new Uri(url);
        if (entry.AbsolutePath == "/mooc-ans/android/mtaskmsgspecial")
        {
            var query = HttpUtility.ParseQueryString(entry.Query);
            workId = query["taskrefId"];
            courseId = query["courseId"];
            classId = query["clazzId"];
            if (!string.IsNullOrWhiteSpace(workId))
                desktopSearch = DesktopList + "?search=" + Uri.EscapeDataString(homeworkTitle);
        }
        Shown += async (_, _) =>
        {
            try { (await InitializeBrowser()).Navigate(desktopSearch ?? requestedUrl); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                if (!IsDisposed)
                    status.Text = T("无法打开作业窗口。请关闭窗口后重试。", "Could not open the assignment. Close the window and try again.");
            }
        };
    }

    private HomeworkDetails(CoreWebView2Environment environment, string profile, string heading, bool isAttachmentPreview)
    {
        this.environment = environment;
        this.profile = profile;
        this.isAttachmentPreview = isAttachmentPreview;
        Icon = Program.WindowIcon;
        Font = new Font("Microsoft YaHei UI", 10F);
        StartPosition = isAttachmentPreview ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        ShowInTaskbar = !isAttachmentPreview;
        MinimumSize = new Size(640, 460);
        ClientSize = new Size(1240, 820);

        var header = new Panel { Dock = DockStyle.Top, Height = 71, Padding = new Padding(18, 8, 18, 7), BackColor = Color.FromArgb(241, 246, 250) };
        title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        title.ForeColor = Color.FromArgb(21, 37, 56);
        title.TextAlign = ContentAlignment.MiddleLeft;
        header.Controls.Add(title);
        header.Controls.Add(status);
        Controls.Add(web);
        Controls.Add(header);

        Text = title.Text = heading;
        status.Text = T("正在准备附件…", "Preparing attachment…");
    }

    private string LoadingStatus => isAttachmentPreview
        ? T("正在加载附件…", "Loading attachment…") : T("正在加载学习通网页…", "Loading Chaoxing page…");

    private async Task<CoreWebView2> InitializeBrowser()
    {
        await web.EnsureCoreWebView2Async(environment, Form1.ProfileOptions(environment, profile));
        if (IsDisposed) throw new InvalidOperationException();
        var core = web.CoreWebView2;
        Form1.ConfigureBrowser(core);
        await HomeworkPaste.Attach(web, core, message => { if (!IsDisposed) status.Text = message; });
        core.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind != CoreWebView2PermissionKind.MultipleAutomaticDownloads || !IsLearningAddress(e.Uri))
                return;
            // Each file still requires a path selected in the Windows save dialog.
            e.SavesInProfile = false;
            e.State = CoreWebView2PermissionState.Allow;
        };
        core.NavigationStarting += (_, e) =>
        {
            if (!IsLearningAddress(e.Uri) && !(isAttachmentPreview && (e.Uri == "about:blank" || IsHttpsAddress(e.Uri))))
            {
                e.Cancel = true;
                status.Text = T("此页面地址无法在学习通窗口打开。", "This page cannot be opened in the Chaoxing window.");
                return;
            }
            navigationId = e.NavigationId;
            status.Text = LoadingStatus;
        };
        core.NewWindowRequested += async (_, e) => await OpenAttachmentWindow(e);
        core.DownloadStarting += async (_, e) => await SaveDownload(e);
        core.NavigationCompleted += async (_, e) =>
        {
            if (e.NavigationId != navigationId) return;
            if (!e.IsSuccess || e.HttpStatusCode >= 400)
            {
                if (e.WebErrorStatus == CoreWebView2WebErrorStatus.ConnectionAborted && e.HttpStatusCode == 0)
                {
                    string navigationStatus = status.Text;
                    if (navigationStatus != LoadingStatus) return;
                    await Task.Delay(400);
                    if (IsDisposed || e.NavigationId != navigationId || status.Text != navigationStatus) return;
                }
                if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    status.Text = isAttachmentPreview ? T("附件加载失败。请从作业页面重新打开。", "Could not load the attachment. Reopen it from the assignment.") : T("作业页面加载失败。请重新打开作业。", "Could not load the assignment page. Reopen the assignment.");
                return;
            }
            if (desktopSearch is not null && IsDesktopList(core.Source))
            {
                await OpenDesktopResult(core, e.NavigationId);
                return;
            }
            if (core.Source == "about:blank") return;
            hasPreviewPage = true;
            status.Text = Form1.IsLogin(core.Source) ? T("学习通要求重新登录。登录后即可继续查看。", "Chaoxing requires you to sign in again to continue.") :
                isAttachmentPreview && Uri.TryCreate(core.Source, UriKind.Absolute, out var source) && source.Host.Length > 0
                    ? T($"附件预览 · {source.IdnHost}", $"Attachment preview · {source.IdnHost}") : T("学习通网页", "Chaoxing website");
        };
        core.ProcessFailed += (_, _) => status.Text = T("网页遇到问题。请关闭窗口后重试。", "The page encountered a problem. Close the window and try again.");
        return core;
    }

    private async Task OpenAttachmentWindow(CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        bool blank = string.IsNullOrEmpty(args.Uri) || args.Uri == "about:blank";
        if (!IsLearningAddress(args.Uri) && !(args.IsUserInitiated && (blank || IsHttpsAddress(args.Uri))))
        {
            status.Text = T("此附件地址无法在学习通窗口打开。", "This attachment cannot be opened in the Chaoxing window.");
            return;
        }
        var deferral = args.GetDeferral();
        HomeworkDetails? preview = null;
        try
        {
            await Task.Yield();
            if (IsDisposed) return;
            preview = new HomeworkDetails(environment, profile, T("学习通附件", "Chaoxing attachment"), true);
            preview.Show(this);
            args.NewWindow = await preview.InitializeBrowser();
            preview = null;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            if (!IsDisposed) status.Text = T("无法打开附件窗口，请重试。", "Could not open the attachment window. Try again.");
        }
        finally
        {
            preview?.Dispose();
            deferral.Complete();
        }
    }

    private async Task SaveDownload(CoreWebView2DownloadStartingEventArgs args)
    {
        args.Handled = true;
        var deferral = args.GetDeferral();
        await Task.Yield();
        await downloadPrompt.WaitAsync();
        try
        {
            if (IsDisposed)
            {
                args.Cancel = true;
                return;
            }
            status.Text = T("请选择附件保存位置…", "Choose where to save the attachment…");
            var path = ChooseDownloadPath(args.ResultFilePath);
            if (path is null)
            {
                args.Cancel = true;
                SetDownloadResult(T("已取消下载。", "Download canceled."));
                return;
            }

            args.ResultFilePath = path;
            var download = args.DownloadOperation;
            string filename = Path.GetFileName(path);
            status.Text = T($"正在下载 · {filename}", $"Downloading · {filename}");
            void StateChanged(object? sender, object e)
            {
                if (download.State == CoreWebView2DownloadState.InProgress) return;
                download.StateChanged -= StateChanged;
                if (!IsDisposed)
                    SetDownloadResult(download.State == CoreWebView2DownloadState.Completed
                        ? T($"已保存 · {filename}", $"Saved · {filename}") : T($"下载中断 · {filename}。请检查网络或保存位置后重试。", $"Download interrupted · {filename}. Check your connection or save location and try again."));
            }
            download.StateChanged += StateChanged;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or Win32Exception or ArgumentException)
        {
            args.Cancel = true;
            if (!IsDisposed) SetDownloadResult(T("无法保存附件，请换一个保存位置后重试。", "Could not save the attachment. Choose a different location and try again."));
        }
        finally
        {
            downloadPrompt.Release();
            deferral.Complete();
        }
    }

    private string? ChooseDownloadPath(string suggestedPath)
    {
        string filename = Path.GetFileName(suggestedPath);
        if (string.IsNullOrWhiteSpace(filename)) filename = T("学习通附件", "Chaoxing attachment");
        using var dialog = new SaveFileDialog
        {
            Title = T("保存学习通附件", "Save Chaoxing attachment"),
            FileName = filename,
            InitialDirectory = Path.GetDirectoryName(suggestedPath) ?? "",
            DefaultExt = Path.GetExtension(filename).TrimStart('.'),
            Filter = T("所有文件 (*.*)|*.*", "All files (*.*)|*.*"),
            RestoreDirectory = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private void SetDownloadResult(string message)
    {
        status.Text = message;
        if (isAttachmentPreview && !hasPreviewPage && Owner is HomeworkDetails opener)
        {
            opener.status.Text = message;
            BeginInvoke(Close);
        }
    }

    private static bool IsLearningAddress(string address) =>
        TryGetHttpsAddress(address, out var uri) &&
        (Form1.IsTrusted(uri.AbsoluteUri) || uri.Host == "cldisk.com" || uri.Host.EndsWith(".cldisk.com", StringComparison.OrdinalIgnoreCase));

    private static bool IsHttpsAddress(string address) => TryGetHttpsAddress(address, out _);

    private static bool TryGetHttpsAddress(string address, out Uri uri) =>
        Uri.TryCreate(address?.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) == true ? address[5..] : address,
            UriKind.Absolute, out uri!) && uri.Scheme == Uri.UriSchemeHttps;

    private static bool IsDesktopList(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Host == "mooc1-api.chaoxing.com" &&
        uri.AbsolutePath == "/mooc-ans/mooc2/work/all-task";

    private async Task OpenDesktopResult(CoreWebView2 core, ulong currentNavigation)
    {
        string keys = JsonSerializer.Serialize(new { workId, courseId, classId });
        string script = """
            (keys => {
              for (const row of document.querySelectorAll('li[data][onclick*="goTask"]')) {
                try {
                  const url = new URL(row.getAttribute('data'), location.href);
                  const query = url.searchParams;
                  if (url.pathname.endsWith('/mooc2/work/task') &&
                      query.get('workId') === keys.workId &&
                      (!keys.courseId || query.get('courseId') === keys.courseId) &&
                      (!keys.classId || query.get('classId') === keys.classId)) return url.href;
                } catch {}
              }
              return null;
            })
            """ + $"({keys})";
        string? url = null;
        try
        {
            var json = await core.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(8));
            url = JsonSerializer.Deserialize<string>(json);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or JsonException or TimeoutException)
        {
            // The original link remains available if the desktop search cannot be read.
        }
        if (!IsDisposed && navigationId == currentNavigation)
            core.Navigate(url is not null && Form1.IsTrusted(url) ? url : requestedUrl!);
    }
}
