using System;
using System.Drawing;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

internal static class Dialogs
{
    private const MessageBoxOptions TopMost = (MessageBoxOptions)0x00040000; // MB_TOPMOST

    public static void ShowError(string message)
    {
        MessageBox.Show(
            message,
            L10n.T(L10nKey.ErrorTitle),
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button1,
            TopMost);
    }

    /// <summary>Warning with two custom buttons. Returns true when the second one is chosen.</summary>
    public static bool ChooseSecond(string message, string firstButton, string secondButton)
    {
        using var form = new DialogForm(L10n.T(L10nKey.ErrorTitle));
        var text = new Label
        {
            Text = message,
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            Margin = new Padding(0, 0, 0, 14),
        };
        Button first = DialogForm.MakeButton(firstButton, DialogResult.OK);
        Button second = DialogForm.MakeButton(secondButton, DialogResult.No);

        form.Body.Controls.Add(text);
        form.Body.Controls.Add(DialogForm.ButtonRow(first, second));
        form.AcceptButton = first;
        form.CancelButton = first;
        return form.ShowDialog() == DialogResult.No;
    }

    /// <summary>Asks for a custom disconnect delay. Null when cancelled; invalid input reports an error.</summary>
    public static int? AskCustomTimerMinutes()
    {
        using var form = new DialogForm(L10n.T(L10nKey.CustomTimerTitle));
        var prompt = new Label
        {
            Text = L10n.T(L10nKey.CustomTimerPrompt),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        };

        var hours = new TextBox { Text = "0", Width = 56, TextAlign = HorizontalAlignment.Right, MaxLength = 6 };
        var minutes = new TextBox { Text = "30", Width = 56, TextAlign = HorizontalAlignment.Right, MaxLength = 6 };
        var fields = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 14),
        };
        fields.Controls.Add(hours);
        fields.Controls.Add(UnitLabel(L10n.T(L10nKey.HoursUnit), rightGap: 14));
        fields.Controls.Add(minutes);
        fields.Controls.Add(UnitLabel(L10n.T(L10nKey.MinutesUnit), rightGap: 0));

        Button start = DialogForm.MakeButton(L10n.T(L10nKey.StartTimer), DialogResult.OK);
        Button cancel = DialogForm.MakeButton(L10n.T(L10nKey.Cancel), DialogResult.Cancel);

        form.Body.Controls.Add(prompt);
        form.Body.Controls.Add(fields);
        form.Body.Controls.Add(DialogForm.ButtonRow(start, cancel));
        form.AcceptButton = start;
        form.CancelButton = cancel;
        form.ActiveControl = hours;

        if (form.ShowDialog() != DialogResult.OK)
        {
            return null;
        }

        int? total = TimeFormat.ParseCustomDurationMinutes(hours.Text, minutes.Text);
        if (total is null)
        {
            ShowError(L10n.T(L10nKey.CustomTimerInvalid));
        }
        return total;
    }

    private static Label UnitLabel(string text, int rightGap) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(2, 6, rightGap, 0),
    };
}

/// <summary>Small fixed, always-on-top dialog that sizes itself to a vertical stack of controls.</summary>
internal sealed class DialogForm : Form
{
    public DialogForm(string title)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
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
        Padding = new Padding(16);

        Body = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        Controls.Add(Body);
        ResumeLayout(false);
        PerformLayout();
    }

    public FlowLayoutPanel Body { get; }

    public static Button MakeButton(string text, DialogResult result) => new()
    {
        Text = text,
        DialogResult = result,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(88, 27),
        Padding = new Padding(8, 0, 8, 0),
        Margin = new Padding(8, 0, 0, 0),
    };

    public static FlowLayoutPanel ButtonRow(params Button[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0),
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }
}
