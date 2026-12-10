using static StudyTasks.UiText;

namespace StudyTasks;

internal sealed class UpdatePrompt : Form
{
    internal UpdatePrompt(UpdateResult update)
    {
        Text = T("发现新版本", "Update available");
        Icon = Program.WindowIcon;
        Font = new Font("Microsoft YaHei UI", 10F);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(540, 300);
        var message = new Label { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 0),
            Text = T($"当前版本：v{UpdateService.CurrentVersion.ToString(3)}\n最新版本：v{update.Latest!.ToString(3)}\n更新源：{update.SourceName}\n\n", $"Current version v{UpdateService.CurrentVersion.ToString(3)}\nLatest version v{update.Latest!.ToString(3)}\nSource {update.SourceName}\n\n") +
                update.Notice + T("是否前往下载更新？\n你可以在「设置」中关闭「启动时自动检查更新」。", "Open the download page?\nYou can turn off startup update checks in Settings.") };
        var yes = Form1.MakeButton(T("是，前往下载", "Download"), true);
        yes.DialogResult = DialogResult.Yes;
        var no = Form1.MakeButton(T("暂不更新", "Later"));
        no.DialogResult = DialogResult.No;
        AcceptButton = yes;
        CancelButton = no;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(22, 8, 0, 0) };
        actions.Controls.AddRange([yes, no]);
        Controls.Add(message);
        Controls.Add(actions);
    }
}
