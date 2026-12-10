using static StudyTasks.UiText;

namespace StudyTasks;

internal sealed class PasteConfirmationDialog : Form
{
    internal PasteConfirmationDialog(bool direct)
    {
        Text = T("粘贴辅助", "Paste assistant");
        Icon = Program.WindowIcon;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        Font = new Font("Microsoft YaHei UI", 10F);
        ClientSize = new Size(454, 155);

        var title = new Label
        {
            Text = direct
                ? T("将剪贴板中的文本粘贴到当前答题框？", "Paste clipboard text into this answer?")
                : T("检测到此文本框无法粘贴，是否强制粘贴？", "This answer field blocked pasting. Paste anyway?"),
            AutoSize = false, Dock = DockStyle.Top, Height = 56,
            Padding = new Padding(22, 20, 16, 0), Font = new Font(Font, FontStyle.Bold)
        };
        var description = new Label
        {
            Text = T("使用原光标或选区，按纯文本插入。", "Insert plain text at the original cursor or selection."),
            Dock = DockStyle.Fill, Padding = new Padding(22, 3, 16, 0)
        };
        var paste = Form1.MakeButton(T("粘贴纯文本", "Paste plain text"), true);
        paste.DialogResult = DialogResult.OK;
        var cancel = Form1.MakeButton(T("取消", "Cancel"));
        cancel.DialogResult = DialogResult.Cancel;
        CancelButton = cancel;
        AcceptButton = cancel;
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 7, 12, 0), WrapContents = false
        };
        actions.Controls.AddRange([paste, cancel]);
        Controls.AddRange([description, title, actions]);
    }
}
