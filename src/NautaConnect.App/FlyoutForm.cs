using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

internal enum FlyoutState
{
    Disconnected,
    Working,
    Connected,
    Reconnecting,
}

/// <summary>Everything the flyout shows, computed by the tray controller.</summary>
internal sealed class FlyoutModel
{
    public FlyoutState State { get; set; }
    public string StatusText { get; set; } = string.Empty;
    /// <summary>Account of the session while connected; otherwise the account that connects next.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>True while another saved account can be chosen (not during a session).</summary>
    public bool CanSwitchAccount { get; set; }
    public string Elapsed { get; set; } = "0:00:00";
    public string? TimeLeft { get; set; }

    /// <summary>Remaining time of the disconnect timer; null when no timer is set.</summary>
    public string? TimerCountdown { get; set; }

    /// <summary>Why auto-reconnect stopped, if it did.</summary>
    public string? ErrorText { get; set; }
}

/// <summary>What the flyout can ask the tray controller to do.</summary>
internal sealed class FlyoutActions
{
    public Action Connect { get; set; } = () => { };
    public Action Disconnect { get; set; } = () => { };
    public Action CancelReconnect { get; set; } = () => { };
    public Action RefreshTimeLeft { get; set; } = () => { };
    public Action<int> StartTimer { get; set; } = _ => { };
    public Action CancelTimer { get; set; } = () => { };
    public Action CustomTimer { get; set; } = () => { };
    public Action OpenSettings { get; set; } = () => { };

    /// <summary>Lets the user choose the account; the control is where the choices should appear.</summary>
    public Action<Control> PickAccount { get; set; } = _ => { };
    public Action Exit { get; set; } = () => { };
}

/// <summary>
/// Panel that opens above the tray icon. The paid session clock is the main
/// element; one primary button connects or disconnects.
/// </summary>
internal sealed class FlyoutForm : Form
{
    private const int LogicalWidth = 336;
    private const int CsDropShadow = 0x00020000;
    private const int WsExToolWindow = 0x00000080;
    private static readonly int[] TimerPresetsMinutes = { 5, 15, 30, 60, 120 };

    private readonly FlyoutActions _actions;
    private readonly Palette _palette = Theme.Current;

    private readonly Label _status;
    private readonly Label _user;
    private readonly Label _clock;
    private readonly Label _caption;
    private readonly Label _leftCaption;
    private readonly Label _leftValue;
    private readonly Label _error;
    private readonly Label _timerCaption;
    private readonly FlatButton _account;
    private readonly FlatButton _refresh;
    private readonly FlatButton _primary;
    private readonly FlatButton _cancelTimer;
    private readonly FlatButton _settings;
    private readonly FlatButton _exit;
    private readonly List<FlatButton> _chips = new();

    private FlyoutModel _model = new();
    private string _layoutKey = string.Empty;
    private Rectangle _dot;
    private Color _dotColor;
    private int _dividerY;
    private int _hiddenAtTick;

    public FlyoutForm(FlyoutActions actions)
    {
        _actions = actions;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = _palette.Window;
        ForeColor = _palette.Text;
        Font = Theme.Body();
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "NautaConnectPlus";

        _status = MakeLabel(Theme.Semibold(10f), _palette.Text);
        _user = MakeLabel(Theme.Body(9f), _palette.Muted);
        _user.AutoSize = false;
        _user.AutoEllipsis = true;
        _user.TextAlign = ContentAlignment.MiddleRight;
        _clock = MakeLabel(Theme.Display(31f), _palette.Text);
        _caption = MakeLabel(Theme.Body(9.25f), _palette.Muted);
        _leftCaption = MakeLabel(Theme.Body(), _palette.Muted);
        _leftValue = MakeLabel(Theme.Semibold(), _palette.Text);
        _error = MakeLabel(Theme.Body(9.25f), _palette.Danger);
        _timerCaption = MakeLabel(Theme.Body(9.25f), _palette.Muted);

        _account = new FlatButton(ButtonKind.Ghost, string.Empty, "\uE70D")
        {
            GlyphTrailing = true,
            Font = Theme.Body(9f),
            AccessibleName = L10n.T(L10nKey.Account),
        };
        _account.Click += (_, _) => _actions.PickAccount(_account);

        _refresh = new FlatButton(ButtonKind.Ghost, Theme.HasIconFont ? string.Empty : "↻", "\uE72C")
        {
            AccessibleName = L10n.T(L10nKey.RefreshTimeLeft),
        };
        _refresh.Size = new Size(Theme.Px(32), Theme.Px(30));
        _refresh.Click += (_, _) => _actions.RefreshTimeLeft();

        _primary = new FlatButton(ButtonKind.Primary, L10n.T(L10nKey.Connect));
        _primary.Click += (_, _) => RunPrimaryAction();

        _cancelTimer = new FlatButton(ButtonKind.Chip, L10n.T(L10nKey.CancelTimer), "\uE711");
        _cancelTimer.Click += (_, _) => _actions.CancelTimer();

        foreach (int minutes in TimerPresetsMinutes)
        {
            int preset = minutes;
            var chip = new FlatButton(ButtonKind.Chip, PresetLabel(preset));
            chip.Click += (_, _) => _actions.StartTimer(preset);
            _chips.Add(chip);
        }
        var custom = new FlatButton(ButtonKind.Chip, Theme.HasIconFont ? string.Empty : "…", "\uE712")
        {
            AccessibleName = L10n.T(L10nKey.CustomTimer),
        };
        custom.Click += (_, _) => _actions.CustomTimer();
        _chips.Add(custom);

        _settings = new FlatButton(ButtonKind.Ghost, L10n.T(L10nKey.Settings).TrimEnd('…', '.'), "\uE713");
        _settings.Click += (_, _) => _actions.OpenSettings();
        _exit = new FlatButton(ButtonKind.Ghost, L10n.T(L10nKey.Exit));
        _exit.Click += (_, _) => _actions.Exit();

        Controls.AddRange(new Control[]
        {
            _status, _user, _account, _clock, _caption, _leftCaption, _leftValue, _refresh, _error,
            _primary, _timerCaption, _cancelTimer,
        });
        Controls.AddRange(_chips.ToArray());
        Controls.Add(_settings);
        Controls.Add(_exit);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ClassStyle |= CsDropShadow;
            parameters.ExStyle |= WsExToolWindow;
            return parameters;
        }
    }

    /// <summary>Keeps the flyout open while one of its own menus has the focus.</summary>
    public bool KeepOpen { get; set; }

    /// <summary>Hides the flyout.</summary>
    public void Dismiss() => HideFlyout();

    /// <summary>Shows the flyout, or hides it when it was just dismissed by the same click.</summary>
    public void Toggle(FlyoutModel model)
    {
        // Clicking the tray icon while the flyout is open deactivates (hides) it first.
        if (Visible || unchecked(Environment.TickCount - _hiddenAtTick) < 300)
        {
            HideFlyout();
            return;
        }

        Render(model);
        PlaceNearTray();
        Show();
        Activate();
        _primary.Select();
    }

    /// <summary>Updates the content; lays out again only when the set of visible parts changes.</summary>
    public void Render(FlyoutModel model)
    {
        _model = model;

        _status.Text = model.StatusText;
        _user.Text = model.Username;
        _account.Text = model.Username.Length > 0 ? model.Username : L10n.T(L10nKey.AddAccount);
        _account.Invalidate();
        _clock.Text = model.Elapsed;
        _clock.ForeColor = model.State == FlyoutState.Connected ? _palette.Text : _palette.Muted;
        _caption.Text = model.State == FlyoutState.Connected
            ? L10n.T(L10nKey.SessionTime)
            : model.State == FlyoutState.Disconnected ? L10n.T(L10nKey.ConnectHint) : string.Empty;
        _leftCaption.Text = L10n.T(L10nKey.TimeLeft);
        _leftValue.Text = string.IsNullOrEmpty(model.TimeLeft) ? "—" : model.TimeLeft!;
        bool hasTimer = !string.IsNullOrEmpty(model.TimerCountdown);
        _error.Text = string.IsNullOrEmpty(model.ErrorText)
            ? string.Empty
            : L10n.T(L10nKey.ReconnectFailedTitle) + ": " + model.ErrorText;
        _timerCaption.Text = !hasTimer
            ? L10n.T(L10nKey.DisconnectTimer)
            : L10n.T(L10nKey.DisconnectIn) + " " + model.TimerCountdown;

        _primary.Enabled = model.State != FlyoutState.Working;
        _primary.Text = model.State switch
        {
            FlyoutState.Connected => L10n.T(L10nKey.Disconnect),
            FlyoutState.Reconnecting => L10n.T(L10nKey.CancelReconnect),
            FlyoutState.Working => L10n.T(L10nKey.StatusWorking),
            _ => L10n.T(L10nKey.Connect),
        };
        _primary.Invalidate();

        _dotColor = model.State switch
        {
            FlyoutState.Connected => _palette.Success,
            FlyoutState.Disconnected => _palette.Muted,
            _ => _palette.Warning,
        };

        string key = model.State + "|" + _error.Text + "|" + hasTimer
            + "|" + model.StatusText.Length + "|" + _leftValue.Text.Length
            + "|" + model.CanSwitchAccount + "|" + _account.Text;
        if (key != _layoutKey)
        {
            _layoutKey = key;
            ArrangeControls();
        }
        Invalidate(_dot);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyRoundedCorners(Handle);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!KeepOpen)
        {
            HideFlyout();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            HideFlyout();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;

        // Border for Windows builds without rounded, DWM-drawn window borders.
        using (var border = new Pen(_palette.Line))
        {
            g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            int pad = Theme.Px(18);
            g.DrawLine(border, pad, _dividerY, ClientSize.Width - pad, _dividerY);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var dot = new SolidBrush(_dotColor);
        g.FillEllipse(dot, _dot);
    }

    private void HideFlyout()
    {
        if (Visible)
        {
            _hiddenAtTick = Environment.TickCount;
            Hide();
        }
    }

    private void RunPrimaryAction()
    {
        switch (_model.State)
        {
            case FlyoutState.Disconnected:
                _actions.Connect();
                break;
            case FlyoutState.Connected:
                _actions.Disconnect();
                break;
            case FlyoutState.Reconnecting:
                _actions.CancelReconnect();
                break;
        }
    }

    private void ArrangeControls()
    {
        SuspendLayout();
        int pad = Theme.Px(18);
        int width = Theme.Px(LogicalWidth);
        int content = width - 2 * pad;
        bool connected = _model.State == FlyoutState.Connected;
        int y = pad;

        // Status line with the account on the right.
        int dotSize = Theme.Px(9);
        _status.Location = new Point(pad + dotSize + Theme.Px(8), y);
        _dot = new Rectangle(pad, y + (_status.PreferredHeight - dotSize) / 2 + 1, dotSize, dotSize);
        int userLeft = _status.Left + _status.PreferredWidth + Theme.Px(12);
        _user.SetBounds(userLeft, y, Math.Max(0, width - pad - userLeft), _status.PreferredHeight);

        // While disconnected the account is a button that opens the list of saved accounts.
        bool canSwitch = _model.CanSwitchAccount;
        _user.Visible = !canSwitch;
        _account.Visible = canSwitch;
        if (canSwitch)
        {
            int accountHeight = Theme.Px(26);
            int accountRight = width - pad + Theme.Px(10);
            int accountWidth = Math.Min(
                _account.GetPreferredSize(Size.Empty).Width,
                Math.Max(0, accountRight - userLeft));
            _account.SetBounds(
                accountRight - accountWidth,
                y + (_status.PreferredHeight - accountHeight) / 2,
                accountWidth,
                accountHeight);
        }
        y += _status.PreferredHeight + Theme.Px(12);

        // The session clock.
        _clock.Location = new Point(pad - Theme.Px(4), y);
        y += _clock.PreferredHeight - Theme.Px(4);
        // Visible reads false for every child while the form itself is hidden,
        // so layout decisions use locals instead of reading the property back.
        bool showCaption = _caption.Text.Length > 0;
        _caption.Visible = showCaption;
        if (showCaption)
        {
            _caption.Location = new Point(pad, y);
            y += _caption.PreferredHeight;
        }
        y += Theme.Px(14);

        _leftCaption.Visible = _leftValue.Visible = _refresh.Visible = connected;
        if (connected)
        {
            int rowHeight = _refresh.Height;
            _leftCaption.Location = new Point(pad, y + (rowHeight - _leftCaption.PreferredHeight) / 2);
            _leftValue.Location = new Point(
                _leftCaption.Left + _leftCaption.PreferredWidth + Theme.Px(8),
                y + (rowHeight - _leftValue.PreferredHeight) / 2);
            _refresh.Location = new Point(width - pad - _refresh.Width, y);
            y += rowHeight + Theme.Px(12);
        }

        bool showError = _error.Text.Length > 0;
        _error.Visible = showError;
        if (showError)
        {
            _error.MaximumSize = new Size(content, 0);
            _error.Location = new Point(pad, y);
            y += _error.GetPreferredSize(new Size(content, 0)).Height + Theme.Px(12);
        }

        _primary.SetBounds(pad, y, content, Theme.Px(40));
        y += _primary.Height + Theme.Px(16);

        _timerCaption.Visible = connected;
        bool showCancelTimer = connected && !string.IsNullOrEmpty(_model.TimerCountdown);
        _cancelTimer.Visible = showCancelTimer;
        foreach (FlatButton chip in _chips)
        {
            chip.Visible = connected;
        }
        if (connected)
        {
            int captionRow = Math.Max(_timerCaption.PreferredHeight, showCancelTimer ? _cancelTimer.Height : 0);
            _timerCaption.Location = new Point(pad, y + (captionRow - _timerCaption.PreferredHeight) / 2);
            if (showCancelTimer)
            {
                _cancelTimer.Location = new Point(width - pad - _cancelTimer.Width, y);
            }
            y += captionRow + Theme.Px(8);

            // The presets share the row evenly; the "custom" chip at the end is icon-sized.
            int gap = Theme.Px(6);
            int customWidth = Theme.Px(36);
            int presetWidth = (content - customWidth - gap * (_chips.Count - 1)) / (_chips.Count - 1);
            int x = pad;
            for (int i = 0; i < _chips.Count; i++)
            {
                bool isCustom = i == _chips.Count - 1;
                _chips[i].SetBounds(x, y, isCustom ? width - pad - x : presetWidth, _chips[i].Height);
                x += presetWidth + gap;
            }
            y += _chips[0].Height + Theme.Px(16);
        }

        _dividerY = y;
        y += Theme.Px(8);
        _settings.Location = new Point(pad - Theme.Px(10), y);
        _exit.Location = new Point(width - pad + Theme.Px(10) - _exit.Width, y);
        y += _settings.Height + Theme.Px(8);

        ClientSize = new Size(width, y);
        ResumeLayout(false);
        Invalidate();
        if (Visible)
        {
            PlaceNearTray();
        }
    }

    private void PlaceNearTray()
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int margin = Theme.Px(12);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
    }

    private Label MakeLabel(Font font, Color color) => new()
    {
        AutoSize = true,
        Font = font,
        ForeColor = color,
        BackColor = _palette.Window,
        UseMnemonic = false,
        Margin = Padding.Empty,
    };

    private static string PresetLabel(int minutes) =>
        minutes < 60 ? minutes + " m" : minutes / 60 + " h";
}
