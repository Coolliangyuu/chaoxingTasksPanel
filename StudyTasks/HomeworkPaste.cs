using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Runtime.InteropServices;
using System.Text.Json;
using static StudyTasks.UiText;

namespace StudyTasks;

internal static class HomeworkPaste
{
    private const string BrowserPaste = """{"type":"rawKeyDown","key":"Unidentified","commands":["Paste"]}""";
    private const string BrowserPastePlain = """{"type":"rawKeyDown","key":"Unidentified","commands":["PasteAndMatchStyle"]}""";
    private const string CtrlV = """{"type":"rawKeyDown","key":"v","code":"KeyV","windowsVirtualKeyCode":86,"modifiers":2,"commands":["Paste"]}""";
    private const string CtrlShiftV = """{"type":"rawKeyDown","key":"V","code":"KeyV","windowsVirtualKeyCode":86,"modifiers":10,"commands":["PasteAndMatchStyle"]}""";
    private const string ShiftInsert = """{"type":"rawKeyDown","key":"Insert","code":"Insert","windowsVirtualKeyCode":45,"modifiers":8,"commands":["Paste"]}""";

    internal static async Task Attach(WebView2 view, CoreWebView2 browser, Action<string> showStatus)
    {
        var frames = new Dictionary<CoreWebView2Frame, string?>();
        browser.Settings.IsWebMessageEnabled = true;
        string requestKey = "paste:" + Guid.NewGuid().ToString("N");
        bool assignmentPage = false;
        bool running = false;
        bool acceptFollowUp = false;
        (Func<string, Task<string>> Execute, string Ticket)? retry = null;
        Func<Task>? pending = null;
        long documentVersion = 0;

        void TrackFrame(object? sender, CoreWebView2FrameCreatedEventArgs e)
        {
            var frame = e.Frame;
            if (!frames.TryAdd(frame, null)) return;
            frame.NavigationStarting += (_, navigation) => frames[frame] = navigation.Uri;
            frame.Destroyed += (_, _) => frames.Remove(frame);
            frame.FrameCreated += TrackFrame;
            frame.WebMessageReceived += (_, message) =>
            {
                if (frames.ContainsKey(frame) && IsEditorFrame(message.Source)) RequestFromEditor(message);
            };
        }
        browser.FrameCreated += TrackFrame;
        browser.WebMessageReceived += (_, message) =>
        {
            if (IsAssignment(message.Source)) RequestFromEditor(message);
        };
        browser.SourceChanged += (_, e) =>
        {
            if (e.IsNewDocument)
            {
                documentVersion++;
                retry = null;
            }
            assignmentPage = IsAssignment(browser.Source);
        };

        void RequestFromEditor(CoreWebView2WebMessageReceivedEventArgs message)
        {
            if (!assignmentPage || view.IsDisposed || !view.ContainsFocus) return;
            string payload;
            try { payload = message.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; }
            if (payload == requestKey + ":blocked")
                Queue(force: false, keyboard: true, menuFrame: null, blocked: true);
            else if (payload == requestKey + ":direct")
                Queue(force: true, keyboard: true, menuFrame: null);
        }

        string Command(string verb, string ticket, string? value = null) =>
            $"window.chaoxingPanelNativePaste?.({JsonSerializer.Serialize(verb)},{JsonSerializer.Serialize(ticket)},{JsonSerializer.Serialize(value)})";

        Task<string> Hint(bool show) =>
            browser.ExecuteScriptAsync(show ? "window.chaoxingPanelPasteHint?.(true)" : "window.chaoxingPanelPasteHint?.(false)");

        async Task ExpireRetry(string ticket, long version)
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            if (view.IsDisposed || version != documentVersion || retry is not { } old || old.Ticket != ticket) return;
            retry = null;
            try
            {
                await Hint(false);
                if (!view.IsDisposed && version == documentVersion)
                    await old.Execute(Command("clear", ticket));
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { }
        }

        async Task Run(bool force, bool keyboard, string? menuFrame, long version, bool blocked, string browserPaste)
        {
            if (view.IsDisposed || version != documentVersion || !assignmentPage) return;
            if (running)
            {
                // Keep a fresh input received after the previous dialog closed.
                if (acceptFollowUp) pending = () => Run(force, keyboard, menuFrame, version, blocked, browserPaste);
                return;
            }
            if (view.FindForm() is not { Visible: true, Enabled: true } owner ||
                !(owner.ContainsFocus || Form.ActiveForm == owner)) return;
            if (!view.ContainsFocus)
            {
                if (keyboard && owner.ActiveControl != view) return;
                view.Focus();
            }
            running = true;
            var ticket = Guid.NewGuid().ToString("N");
            Func<string, Task<string>>? execute = null;
            bool Current() => !view.IsDisposed && version == documentVersion && assignmentPage;
            bool showingHint = false;
            acceptFollowUp = !force;

            try
            {
                bool repeat = false;
                if (retry is { } old)
                {
                    retry = null;
                    try
                    {
                        if (!force && await old.Execute(Command("repeat", old.Ticket)) == "true")
                        {
                            ticket = old.Ticket;
                            execute = old.Execute;
                            repeat = true;
                        }
                        else
                            await old.Execute(Command("clear", old.Ticket));
                    }
                    catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { }
                    if (!Current()) return;
                    await Hint(false);
                }

                string prepare = Command("prepare", ticket);
                if (execute is null && await browser.ExecuteScriptAsync(prepare) == "true")
                    execute = browser.ExecuteScriptAsync;
                if (execute is null)
                {
                    var candidates = frames.Where(pair => menuFrame is null
                        ? IsEditorFrame(pair.Value) : MatchesFrame(pair.Value, menuFrame)).Select(pair => pair.Key).ToArray();
                    foreach (var frame in candidates)
                    {
                        if (!Current()) return;
                        if (!frames.TryGetValue(frame, out var uri) || !IsEditorFrame(uri)) continue;
                        try
                        {
                            if (await frame.ExecuteScriptAsync(prepare) != "true") continue;
                            execute = frame.ExecuteScriptAsync;
                            break;
                        }
                        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
                    }
                }

                if (!Current()) return;
                if (execute is null)
                {
                    if (!force && !blocked && view.ContainsFocus)
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", browserPaste);
                    else
                        showStatus(T("无法定位答题框。请先点击要粘贴的位置。",
                            "Could not locate the answer field. Click where you want to paste."));
                    return;
                }

                if (!force && !repeat)
                {
                    showingHint = true;
                    await Hint(true);
                    if (!Current()) return;
                    if (!blocked)
                    {
                        // Reproduce the browser action so the page gets its normal paste first.
                        view.Focus();
                        await browser.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", browserPaste);
                        await Task.Delay(400);
                    }
                    if (Current() && await execute(Command("arm", ticket)) == "true" && Current())
                    {
                        retry = (execute, ticket);
                        execute = null;
                        showingHint = false;
                        _ = ExpireRetry(ticket, version);
                    }
                    return;
                }
                if (!Current() || await execute(Command("state", ticket)) != "\"unchanged\"") return;
                if (!Current() || !(owner.ContainsFocus || Form.ActiveForm == owner)) return;

                acceptFollowUp = false;
                using var dialog = new PasteConfirmationDialog(force);
                var result = dialog.ShowDialog(owner);
                acceptFollowUp = true;
                if (result != DialogResult.OK || !Current() ||
                    await execute(Command("state", ticket)) != "\"unchanged\"" || !Current()) return;
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (text.Length == 0)
                {
                    showStatus(T("剪贴板里没有可粘贴的文本。", "The clipboard contains no text to paste."));
                    return;
                }

                if (await execute(Command("insert", ticket, text)) == "true")
                    execute = null; // Insertion already consumed the ticket in the editor.
                else if (Current())
                    showStatus(T("未能写入原答题位置。请重新点击答题框后再试。",
                        "The original answer position is unavailable. Click the answer field and try again."));
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
            {
                if (Current()) showStatus(T("粘贴未完成，请重试。", "Paste could not be completed. Try again."));
            }
            finally
            {
                acceptFollowUp = true;
                if (showingHint && Current())
                {
                    try { await Hint(false); }
                    catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { }
                }
                if (execute is not null && Current())
                {
                    try { await execute(Command("clear", ticket)); }
                    catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
                }
                running = acceptFollowUp = false;
                var next = pending;
                pending = null;
                if (next is not null) await next();
            }
        }

        void Queue(bool force, bool keyboard, string? menuFrame, bool blocked = false, string browserPaste = BrowserPaste)
        {
            if (view.IsDisposed || !view.IsHandleCreated) return;
            long version = documentVersion;
            view.BeginInvoke(async () => await Run(force, keyboard, menuFrame, version, blocked, browserPaste));
        }

        view.KeyDown += (_, e) =>
        {
            if (!assignmentPage) return;
            string? browserPaste = e.KeyData switch
            {
                Keys.Control | Keys.V => CtrlV,
                Keys.Control | Keys.Shift | Keys.V => CtrlShiftV,
                Keys.Shift | Keys.Insert => ShiftInsert,
                _ => null
            };
            if (browserPaste is null) return;
            // WebView2 WinForms raises KeyDown from its accelerator callback.
            e.Handled = true;
            Queue(force: false, keyboard: true, menuFrame: null, browserPaste: browserPaste);
        };

        browser.ContextMenuRequested += (_, e) =>
        {
            var target = e.ContextMenuTarget;
            if (!target.IsEditable || !IsAssignment(target.PageUri) || !IsEditorFrame(target.FrameUri)) return;
            string frameUri = target.FrameUri;
            string page = target.PageUri;
            long menuVersion = documentVersion;
            var items = e.MenuItems;
            // Use a host command for the ordinary Paste menu entry as well as
            // the explicit fallback. Keep the rest of the browser menu intact.
            int lastPaste = -1;
            for (int index = 0; index < items.Count; index++)
            {
                string name = items[index].Name;
                if (name is not ("paste" or "pasteAndMatchStyle")) continue;
                string label = items[index].Label;
                items.RemoveAt(index);
                items.Insert(index, MenuItem(label, force: false,
                    browserPaste: name == "pasteAndMatchStyle" ? BrowserPastePlain : BrowserPaste));
                lastPaste = index;
            }
            items.Insert(lastPaste < 0 ? items.Count : lastPaste + 1, MenuItem(T("粘贴辅助…", "Paste assistant…"), force: true));

            CoreWebView2ContextMenuItem MenuItem(string label, bool force, string browserPaste = BrowserPaste)
            {
                var item = browser.Environment.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) =>
                {
                    if (view.IsDisposed || menuVersion != documentVersion || browser.Source != page) return;
                    Queue(force, keyboard: false, frameUri, browserPaste: browserPaste);
                };
                return item;
            }
        };

        assignmentPage = IsAssignment(browser.Source);
        await browser.AddScriptToExecuteOnDocumentCreatedAsync(Form1.ReadScript("HomeworkPaste.js")
            .Replace("PANEL_PASTE_ENGLISH", English ? "true" : "false", StringComparison.Ordinal)
            .Replace("PANEL_PASTE_REQUEST_KEY", JsonSerializer.Serialize(requestKey), StringComparison.Ordinal));
    }

    private static bool MatchesFrame(string? current, string requested) =>
        current == requested || IsLocalFrame(current) && IsLocalFrame(requested);

    private static bool IsLocalFrame(string? uri) => uri is null or "" or "about:blank" or "about:srcdoc";
    private static bool IsEditorFrame(string? uri) => IsLocalFrame(uri) || Form1.IsTrusted(uri!);

    private static bool IsAssignment(string url) => Form1.IsTrusted(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.AbsolutePath.EndsWith("/android/mtaskmsgspecial", StringComparison.OrdinalIgnoreCase) ||
         System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath,
             @"/work/(?!all-task(?:/|$)|stu-work(?:/|$))[^/]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
}
