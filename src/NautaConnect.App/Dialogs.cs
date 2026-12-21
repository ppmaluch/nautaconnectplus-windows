using System;
using System.Drawing;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

internal static class Dialogs
{
    public static void ShowError(string message)
    {
        using var form = new DialogForm(L10n.T(L10nKey.ErrorTitle));
        FlatButton ok = DialogForm.MakeButton(ButtonKind.Primary, L10n.T(L10nKey.Ok), DialogResult.OK);
        form.Body.Controls.Add(form.MakeText(message));
        form.Body.Controls.Add(DialogForm.ButtonRow(ok));
        form.AcceptButton = ok;
        form.CancelButton = ok;
        form.ShowDialog();
    }

    /// <summary>Warning with two custom buttons. Returns true when the second one is chosen.</summary>
    public static bool ChooseSecond(string message, string firstButton, string secondButton)
    {
        using var form = new DialogForm(L10n.T(L10nKey.ErrorTitle));
        FlatButton first = DialogForm.MakeButton(ButtonKind.Primary, firstButton, DialogResult.OK);
        FlatButton second = DialogForm.MakeButton(ButtonKind.Secondary, secondButton, DialogResult.No);

        form.Body.Controls.Add(form.MakeText(message));
        form.Body.Controls.Add(DialogForm.ButtonRow(second, first));
        form.AcceptButton = first;
        form.CancelButton = first;
        return form.ShowDialog() == DialogResult.No;
    }

    /// <summary>Asks for a custom disconnect delay. Null when cancelled; invalid input reports an error.</summary>
    public static int? AskCustomTimerMinutes()
    {
        using var form = new DialogForm(L10n.T(L10nKey.CustomTimerTitle));
        Label prompt = form.MakeText(L10n.T(L10nKey.CustomTimerPrompt));
        prompt.Margin = new Padding(0, 0, 0, Theme.Px(12));

        var hours = new InputBox(72);
        hours.Box.Text = "0";
        hours.Box.MaxLength = 6;
        hours.Box.TextAlign = HorizontalAlignment.Right;
        hours.Box.AccessibleName = L10n.T(L10nKey.HoursUnit);
        var minutes = new InputBox(72);
        minutes.Box.Text = "30";
        minutes.Box.MaxLength = 6;
        minutes.Box.TextAlign = HorizontalAlignment.Right;
        minutes.Box.AccessibleName = L10n.T(L10nKey.MinutesUnit);

        var fields = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, Theme.Px(20)),
            BackColor = Theme.Current.Window,
        };
        fields.Controls.Add(hours);
        fields.Controls.Add(form.MakeUnit(L10n.T(L10nKey.HoursUnit), rightGap: 16));
        fields.Controls.Add(minutes);
        fields.Controls.Add(form.MakeUnit(L10n.T(L10nKey.MinutesUnit), rightGap: 0));

        FlatButton start = DialogForm.MakeButton(ButtonKind.Primary, L10n.T(L10nKey.StartTimer), DialogResult.OK);
        FlatButton cancel = DialogForm.MakeButton(ButtonKind.Secondary, L10n.T(L10nKey.Cancel), DialogResult.Cancel);

        form.Body.Controls.Add(prompt);
        form.Body.Controls.Add(fields);
        form.Body.Controls.Add(DialogForm.ButtonRow(cancel, start));
        form.AcceptButton = start;
        form.CancelButton = cancel;
        form.ActiveControl = hours.Box;

        if (form.ShowDialog() != DialogResult.OK)
        {
            return null;
        }

        int? total = TimeFormat.ParseCustomDurationMinutes(hours.Box.Text, minutes.Box.Text);
        if (total is null)
        {
            ShowError(L10n.T(L10nKey.CustomTimerInvalid));
        }
        return total;
    }
}

/// <summary>Small fixed, always-on-top themed dialog that sizes itself to a vertical stack of controls.</summary>
internal sealed class DialogForm : Form
{
    public DialogForm(string title)
    {
        Palette palette = Theme.Current;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        Font = Theme.Body();
        BackColor = palette.Window;
        ForeColor = palette.Text;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(Theme.Px(22), Theme.Px(20), Theme.Px(22), Theme.Px(18));

        Body = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            BackColor = palette.Window,
        };
        Controls.Add(Body);
        ResumeLayout(false);
        PerformLayout();
    }

    public FlowLayoutPanel Body { get; }

    public Label MakeText(string text) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        MaximumSize = new Size(Theme.Px(380), 0),
        MinimumSize = new Size(Theme.Px(240), 0),
        Margin = new Padding(0, 0, 0, Theme.Px(20)),
        Font = Theme.Body(10f),
        ForeColor = Theme.Current.Text,
        BackColor = Theme.Current.Window,
    };

    public Label MakeUnit(string text, int rightGap) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(Theme.Px(8), Theme.Px(9), Theme.Px(rightGap), 0),
        ForeColor = Theme.Current.Muted,
        BackColor = Theme.Current.Window,
    };

    public static FlatButton MakeButton(ButtonKind kind, string text, DialogResult result)
    {
        var button = new FlatButton(kind, text) { DialogResult = result };
        button.Size = new Size(Math.Max(button.Width, Theme.Px(96)), Theme.Px(34));
        button.Margin = new Padding(Theme.Px(8), 0, 0, 0);
        return button;
    }

    /// <summary>Right-aligned row; the last button is the rightmost.</summary>
    public static FlowLayoutPanel ButtonRow(params FlatButton[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
            BackColor = Theme.Current.Window,
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }
}
