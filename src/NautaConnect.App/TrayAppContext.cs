using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using NautaConnect.Core;
using Timer = System.Windows.Forms.Timer;

namespace NautaConnect.App;

/// <summary>
/// Owns the tray icon: tooltip with the elapsed time, and the menu with the
/// connect/disconnect actions. All state is touched on the UI thread only.
/// </summary>
internal sealed class TrayAppContext : ApplicationContext
{
    private enum State
    {
        Disconnected,
        Connecting,
        Connected,
        Disconnecting,
        Reconnecting,
    }

    private const string AppName = "NautaConnectPlus";
    private const int MaxTooltipLength = 63;
    private static readonly int[] TimerPresetsMinutes = { 5, 15, 30, 60, 120 };

    private readonly PortalClient _client = new();
    private readonly SessionStore _store = SessionStore.Default;
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu = new();
    private readonly TrayIcons _icons = new();
    private readonly Timer _tickTimer = new() { Interval = 1000 };
    private readonly Timer _healthTimer = new();
    // Lets the network settle after a wake or an adapter change before probing the portal.
    private readonly Timer _settleTimer = new() { Interval = 3000 };

    private State _state = State.Disconnected;
    private int _reconnectAttempt;
    private string? _timeLeft;
    private DateTime? _disconnectDeadlineUtc;
    private string? _lastFatalReconnectError;

    // The account of the connection being kept alive. Auto-reconnect logs in with it,
    // not with whatever account is selected in Settings in the meantime.
    private string? _sessionAccount;

    // True only when a session was started manually in this run or confirmed live at launch.
    private bool _shouldMaintainConnection;
    private bool _isCheckingSession;
    private CancellationTokenSource? _reconnectCts;
    private CancellationTokenSource? _backoffCts;

    private SettingsForm? _settingsForm;
    private FlyoutForm? _flyout;
    private ContextMenuStrip? _accountMenu;
    private ToolStripMenuItem? _statusItem;
    private ToolStripMenuItem? _timerItem;
    private bool _disposed;

    public TrayAppContext()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _menu.ShowImageMargin = false;
        _menu.Opening += (_, e) =>
        {
            RebuildMenu();
            e.Cancel = false;
        };
        _menu.Opened += (_, _) => Theme.ApplyRoundedCorners(_menu.Handle);

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _icons.Get(TrayIconKind.Disconnected),
            Text = AppName,
            Visible = true,
        };
        _notifyIcon.MouseUp += (_, e) =>
        {
            // Left click opens the flyout; right click opens the menu.
            if (e.Button == MouseButtons.Left)
            {
                ToggleFlyout();
            }
        };

        _tickTimer.Tick += (_, _) => OnTick();
        _healthTimer.Tick += (_, _) => PerformHealthCheck();
        _settleTimer.Tick += (_, _) => OnNetworkSettled();
        _tickTimer.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;

        // Restore a session persisted by a previous run, then verify it is still live.
        // Never auto-reconnect on launch if the session expired while the app was closed.
        if (_store.Session != null)
        {
            _state = State.Connected;
            ValidateRestoredSession();
        }
        UpdateTray();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;

            CancelPendingReconnect();
            _tickTimer.Dispose();
            _healthTimer.Dispose();
            _settleTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _icons.Dispose();
            _settingsForm?.Dispose();
            _flyout?.Dispose();
            _accountMenu?.Dispose();
        }
        base.Dispose(disposing);
    }

    // Menu

    private void RebuildMenu()
    {
        var oldItems = new ToolStripItem[_menu.Items.Count];
        _menu.Items.CopyTo(oldItems, 0);
        _menu.Items.Clear();
        foreach (ToolStripItem oldItem in oldItems)
        {
            oldItem.Dispose();
        }
        _timerItem = null;
        _menu.Renderer = new ThemedMenuRenderer();
        _menu.BackColor = Theme.Current.Surface;
        _menu.Font = Theme.Body();

        _statusItem = InfoItem(StatusLine());
        _menu.Items.Add(_statusItem);
        if (_state == State.Disconnected && _lastFatalReconnectError != null)
        {
            _menu.Items.Add(InfoItem(L10n.T(L10nKey.ReconnectFailedTitle) + ": " + _lastFatalReconnectError));
        }
        if (_state == State.Connected)
        {
            _menu.Items.Add(InfoItem(L10n.T(L10nKey.TimeLeft) + ": " + (_timeLeft ?? "—")));
            _menu.Items.Add(ActionItem(L10n.T(L10nKey.RefreshTimeLeft), RefreshTimeLeft));
        }
        _menu.Items.Add(new ToolStripSeparator());

        switch (_state)
        {
            case State.Disconnected:
                _menu.Items.Add(ActionItem(L10n.T(L10nKey.Connect), Connect));
                if (_store.Accounts.Count > 1)
                {
                    _menu.Items.Add(BuildAccountItem());
                }
                break;
            case State.Connected:
                _menu.Items.Add(ActionItem(L10n.T(L10nKey.Disconnect), Disconnect));
                _timerItem = BuildDisconnectTimerItem();
                _menu.Items.Add(_timerItem);
                break;
            case State.Reconnecting:
                _menu.Items.Add(ActionItem(L10n.T(L10nKey.CancelReconnect), CancelReconnect));
                break;
            default:
                _menu.Items.Add(InfoItem(L10n.T(L10nKey.StatusWorking)));
                break;
        }

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(ActionItem(L10n.T(L10nKey.Settings), OpenSettings));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(ActionItem(L10n.T(L10nKey.Quit), ExitThread));
    }

    private static readonly Padding MenuItemPadding = new(Theme.Px(6), Theme.Px(4), Theme.Px(6), Theme.Px(4));

    private static ToolStripMenuItem InfoItem(string text) =>
        new(Escape(text)) { Enabled = false, Padding = MenuItemPadding };

    private static ToolStripMenuItem ActionItem(string text, Action action)
    {
        var item = new ToolStripMenuItem(Escape(text)) { Padding = MenuItemPadding };
        item.Click += (_, _) => action();
        return item;
    }

    // Accounts

    private ToolStripMenuItem BuildAccountItem()
    {
        var item = new ToolStripMenuItem(Escape(L10n.T(L10nKey.Account) + ": " + _store.Username))
        {
            Padding = MenuItemPadding,
        };
        if (item.DropDown is ToolStripDropDownMenu dropDown)
        {
            StyleAccountMenu(dropDown);
        }
        item.DropDownItems.AddRange(BuildAccountChoices());
        return item;
    }

    /// <summary>One checkable entry per saved account, then the way to add or remove accounts.</summary>
    private ToolStripItem[] BuildAccountChoices()
    {
        var items = new List<ToolStripItem>();
        string selected = _store.Username;
        foreach (string account in _store.Accounts)
        {
            string name = account;
            ToolStripMenuItem choice = ActionItem(name, () => SelectAccount(name));
            choice.Checked = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase);
            items.Add(choice);
        }
        items.Add(new ToolStripSeparator());
        items.Add(ActionItem(L10n.T(L10nKey.ManageAccounts), OpenSettings));
        return items.ToArray();
    }

    private static void StyleAccountMenu(ToolStripDropDownMenu menu)
    {
        menu.Renderer = new ThemedMenuRenderer();
        menu.BackColor = Theme.Current.Surface;
        menu.Font = Theme.Body();
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        menu.Opened += (_, _) => Theme.ApplyRoundedCorners(menu.Handle);
    }

    private void ShowAccountMenu(Control anchor)
    {
        if (_store.Accounts.Count == 0)
        {
            OpenSettings();
            return;
        }

        _accountMenu?.Dispose();
        _accountMenu = new ContextMenuStrip();
        StyleAccountMenu(_accountMenu);
        _accountMenu.Items.AddRange(BuildAccountChoices());

        // The flyout closes when it loses the focus; its own menu must not close it.
        FlyoutForm? flyout = anchor.FindForm() as FlyoutForm;
        if (flyout != null)
        {
            flyout.KeepOpen = true;
            _accountMenu.Closed += (_, _) =>
            {
                flyout.KeepOpen = false;
                Form? active = Form.ActiveForm;
                if (active == null || active == flyout)
                {
                    flyout.Activate();
                }
                else
                {
                    flyout.Dismiss();
                }
            };
        }
        _accountMenu.Show(anchor, new System.Drawing.Point(anchor.Width, anchor.Height), ToolStripDropDownDirection.BelowLeft);
    }

    private void SelectAccount(string account)
    {
        if (_store.SelectAccount(account))
        {
            // The last error was about the account that was selected before.
            _lastFatalReconnectError = null;
            UpdateTray();
            if (_settingsForm is { IsDisposed: false })
            {
                _settingsForm.ShowAccounts();
            }
        }
    }

    // Flyout

    private void ToggleFlyout()
    {
        if (_flyout == null || _flyout.IsDisposed)
        {
            _flyout = new FlyoutForm(new FlyoutActions
            {
                Connect = Connect,
                Disconnect = Disconnect,
                CancelReconnect = CancelReconnect,
                RefreshTimeLeft = RefreshTimeLeft,
                StartTimer = minutes =>
                {
                    StartDisconnectTimer(minutes);
                    UpdateTray();
                },
                CancelTimer = () =>
                {
                    _disconnectDeadlineUtc = null;
                    UpdateTray();
                },
                CustomTimer = AskCustomDisconnectTimer,
                OpenSettings = OpenSettings,
                PickAccount = ShowAccountMenu,
                Exit = ExitThread,
            });
        }
        _flyout.Toggle(BuildFlyoutModel());
    }

    private FlyoutModel BuildFlyoutModel() => new()
    {
        State = _state switch
        {
            State.Connected => FlyoutState.Connected,
            State.Disconnected => FlyoutState.Disconnected,
            State.Reconnecting => FlyoutState.Reconnecting,
            _ => FlyoutState.Working,
        },
        StatusText = _state == State.Connected ? L10n.T(L10nKey.StatusConnected) : StatusLine(),
        Username = _state == State.Disconnected ? _store.Username : SessionAccount(),
        CanSwitchAccount = _state == State.Disconnected,
        Elapsed = FormattedElapsed(),
        TimeLeft = _timeLeft,
        TimerCountdown = _disconnectDeadlineUtc is DateTime deadline
            ? TimeFormat.Countdown(deadline - DateTime.UtcNow)
            : null,
        ErrorText = _state == State.Disconnected ? _lastFatalReconnectError : null,
    };

    // Portal messages are shown verbatim; '&' would otherwise become a mnemonic marker.
    private static string Escape(string text) => text.Replace("&", "&&");

    private ToolStripMenuItem BuildDisconnectTimerItem()
    {
        var item = new ToolStripMenuItem(DisconnectTimerTitle()) { Padding = MenuItemPadding };
        if (item.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.ShowImageMargin = false;
            dropDown.BackColor = Theme.Current.Surface;
            dropDown.Opened += (_, _) => Theme.ApplyRoundedCorners(dropDown.Handle);
        }
        if (_disconnectDeadlineUtc != null)
        {
            item.DropDownItems.Add(ActionItem(L10n.T(L10nKey.CancelTimer), () => _disconnectDeadlineUtc = null));
            item.DropDownItems.Add(new ToolStripSeparator());
        }
        foreach (int minutes in TimerPresetsMinutes)
        {
            int preset = minutes;
            item.DropDownItems.Add(ActionItem(PresetTitle(preset), () => StartDisconnectTimer(preset)));
        }
        item.DropDownItems.Add(new ToolStripSeparator());
        item.DropDownItems.Add(ActionItem(L10n.T(L10nKey.CustomTimer), AskCustomDisconnectTimer));
        return item;
    }

    private string StatusLine() => _state switch
    {
        State.Connected => L10n.T(L10nKey.StatusConnected) + " — " + FormattedElapsed(),
        State.Disconnected => L10n.T(L10nKey.StatusDisconnected),
        State.Reconnecting => L10n.T(L10nKey.StatusReconnecting) + " (" + _reconnectAttempt + ")",
        _ => L10n.T(L10nKey.StatusWorking),
    };

    private string DisconnectTimerTitle()
    {
        if (_disconnectDeadlineUtc is DateTime deadline)
        {
            return L10n.T(L10nKey.DisconnectIn) + " " + TimeFormat.Countdown(deadline - DateTime.UtcNow);
        }
        return L10n.T(L10nKey.DisconnectTimer);
    }

    private static string PresetTitle(int minutes)
    {
        if (minutes < 60)
        {
            return minutes + " " + L10n.T(L10nKey.MinutesUnit);
        }
        int hours = minutes / 60;
        return hours + " " + L10n.T(hours == 1 ? L10nKey.HourUnit : L10nKey.HoursUnit);
    }

    /// <summary>Account of the current or interrupted session; the selected account when there is none.</summary>
    private string SessionAccount() => _sessionAccount ?? _store.Session?.Username ?? _store.Username;

    private string FormattedElapsed() =>
        TimeFormat.Elapsed(_store.Session?.Elapsed ?? TimeSpan.Zero);

    // Actions

    private async void Connect()
    {
        if (_state != State.Disconnected)
        {
            return;
        }

        string username = _store.Username;
        string? password = username.Length == 0 ? null : WindowsCredentialStore.LoadPassword(username);
        if (string.IsNullOrEmpty(password))
        {
            Dialogs.ShowError(L10n.T(L10nKey.MissingCredentials));
            OpenSettings();
            return;
        }

        _lastFatalReconnectError = null;
        _sessionAccount = username;
        SetState(State.Connecting);
        try
        {
            PortalSession session = await _client.LoginAsync(username, password!);
            await PersistOrLogoutAsync(session);
            _shouldMaintainConnection = true;
            SetState(State.Connected);
            ScheduleHealthCheck();
            RefreshTimeLeft();
        }
        catch (Exception ex)
        {
            _shouldMaintainConnection = false;
            SetState(State.Disconnected);
            Dialogs.ShowError(ex.Message);
        }
    }

    private async void Disconnect()
    {
        await DisconnectAsync();
    }

    /// <summary>
    /// Ends the live session for the settings window: logs out when connected,
    /// stops reconnecting when the connection was lost. False when a session is
    /// still live afterwards (the logout failed and the session was kept, or a
    /// login or logout is in progress).
    /// </summary>
    private async Task<bool> EndSessionAsync()
    {
        if (_state == State.Reconnecting)
        {
            CancelReconnect();
        }
        else if (_state == State.Connected)
        {
            await DisconnectAsync();
        }
        return _state == State.Disconnected;
    }

    private async Task DisconnectAsync()
    {
        if (_state != State.Connected)
        {
            return;
        }

        bool wasMaintaining = _shouldMaintainConnection;
        _shouldMaintainConnection = false;
        CancelPendingReconnect();
        _healthTimer.Stop();

        PortalSession? session = _store.Session;
        if (session == null)
        {
            ClearSession();
            return;
        }

        SetState(State.Disconnecting);
        try
        {
            await _client.LogoutAsync(session);
            ClearSession();
        }
        catch (Exception ex)
        {
            // Keep the session by default: dropping it would strand the user logged in.
            _shouldMaintainConnection = wasMaintaining;
            SetState(State.Connected);
            ScheduleHealthCheck();
            bool discard = Dialogs.ChooseSecond(ex.Message, L10n.T(L10nKey.KeepSession), L10n.T(L10nKey.DiscardSession));
            if (discard && _state == State.Connected)
            {
                _shouldMaintainConnection = false;
                ClearSession();
            }
        }
    }

    /// <summary>
    /// Persisting the session is what lets a later run log it out. If it cannot be
    /// stored, log out right away so the account does not keep running untracked.
    /// </summary>
    private async Task PersistOrLogoutAsync(PortalSession session)
    {
        try
        {
            _store.Session = session;
        }
        catch (Exception)
        {
            try
            {
                await _client.LogoutAsync(session);
            }
            catch (PortalException)
            {
                // Best effort; the original storage error is reported below.
            }
            throw;
        }
    }

    private void CancelReconnect()
    {
        _shouldMaintainConnection = false;
        CancelPendingReconnect();
        ClearSession();
    }

    private void StartDisconnectTimer(int minutes)
    {
        if (_state != State.Connected)
        {
            return;
        }
        _disconnectDeadlineUtc = DateTime.UtcNow.AddMinutes(minutes);
    }

    private void AskCustomDisconnectTimer()
    {
        int? minutes = Dialogs.AskCustomTimerMinutes();
        if (minutes.HasValue)
        {
            StartDisconnectTimer(minutes.Value);
        }
    }

    private void OpenSettings()
    {
        if (_settingsForm == null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm(
                _store,
                () => _state == State.Disconnected ? null : SessionAccount(),
                EndSessionAsync);
            _settingsForm.Saved += (_, _) => HandleSettingsSaved();
            _settingsForm.AccountsChanged += (_, _) => UpdateTray();
            _settingsForm.Show();
        }
        _settingsForm.Activate();
    }

    private void HandleSettingsSaved()
    {
        switch (_state)
        {
            case State.Connected:
                if (_store.AutoReconnect && _shouldMaintainConnection)
                {
                    ScheduleHealthCheck();
                }
                else
                {
                    _healthTimer.Stop();
                }
                break;
            case State.Reconnecting:
                if (!_store.AutoReconnect)
                {
                    CancelReconnect();
                }
                break;
        }
        UpdateTray();
    }

    // Time left and auto-reconnect

    private async void ValidateRestoredSession()
    {
        PortalSession? session = _store.Session;
        if (session == null)
        {
            return;
        }

        SessionValidation validation = await _client.ValidateSessionAsync(session);
        if (_state != State.Connected || !session.Equals(_store.Session))
        {
            return;
        }

        switch (validation.Kind)
        {
            case SessionValidationKind.Active:
                _timeLeft = validation.TimeLeft;
                _shouldMaintainConnection = true;
                ScheduleHealthCheck();
                break;
            case SessionValidationKind.Expired:
                // Session expired while the app was closed: clean up without reconnecting.
                _shouldMaintainConnection = false;
                ClearSession();
                break;
            case SessionValidationKind.Unreachable:
                _shouldMaintainConnection = false;
                break;
        }
    }

    private async void RefreshTimeLeft()
    {
        PortalSession? session = _store.Session;
        if (session == null)
        {
            return;
        }

        SessionValidation validation = await _client.ValidateSessionAsync(session);
        if (!session.Equals(_store.Session))
        {
            return;
        }

        switch (validation.Kind)
        {
            case SessionValidationKind.Active:
                _timeLeft = validation.TimeLeft;
                break;
            case SessionValidationKind.Expired:
                if (_shouldMaintainConnection && _store.AutoReconnect && _state == State.Connected)
                {
                    BeginAutoReconnect();
                }
                else if (_state == State.Connected)
                {
                    ClearSession();
                }
                break;
        }
    }

    private void ScheduleHealthCheck()
    {
        _healthTimer.Stop();
        if (_state != State.Connected || !_shouldMaintainConnection || !_store.AutoReconnect)
        {
            return;
        }
        _healthTimer.Interval = _store.AutoReconnectIntervalSeconds * 1000;
        _healthTimer.Start();
    }

    private async void PerformHealthCheck()
    {
        PortalSession? session = _store.Session;
        if (_state != State.Connected
            || !_shouldMaintainConnection
            || !_store.AutoReconnect
            || _isCheckingSession
            || session == null)
        {
            return;
        }

        _isCheckingSession = true;
        SessionValidation validation;
        try
        {
            validation = await _client.ValidateSessionAsync(session);
        }
        finally
        {
            _isCheckingSession = false;
        }

        if (_state != State.Connected
            || !_shouldMaintainConnection
            || !_store.AutoReconnect
            || !session.Equals(_store.Session))
        {
            return;
        }

        switch (validation.Kind)
        {
            case SessionValidationKind.Active:
                _timeLeft = validation.TimeLeft;
                break;
            case SessionValidationKind.Expired:
                BeginAutoReconnect();
                break;
        }
    }

    private bool DisconnectDeadlinePassed() =>
        _disconnectDeadlineUtc is DateTime deadline && DateTime.UtcNow >= deadline;

    private async void BeginAutoReconnect()
    {
        if (!_shouldMaintainConnection || !_store.AutoReconnect)
        {
            return;
        }
        if (DisconnectDeadlinePassed())
        {
            _shouldMaintainConnection = false;
            ClearSession();
            return;
        }

        CancelPendingReconnect();
        _healthTimer.Stop();
        _store.Session = null;
        _timeLeft = null;
        _reconnectAttempt = 1;
        SetState(State.Reconnecting);

        var cts = new CancellationTokenSource();
        _reconnectCts = cts;
        try
        {
            await RunReconnectLoopAsync(cts.Token);
        }
        catch (Exception ex)
        {
            // The loop handles portal errors itself; this is storage or another local failure.
            if (!cts.IsCancellationRequested)
            {
                _shouldMaintainConnection = false;
                _lastFatalReconnectError = ex.Message;
                ClearSession();
                NotifyFatalReconnectFailure(ex.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_reconnectCts, cts))
            {
                _reconnectCts = null;
            }
            cts.Dispose();
        }
    }

    private async Task RunReconnectLoopAsync(CancellationToken token)
    {
        int attempt = 1;
        while (!token.IsCancellationRequested && _shouldMaintainConnection && _store.AutoReconnect)
        {
            if (DisconnectDeadlinePassed())
            {
                _shouldMaintainConnection = false;
                ClearSession();
                return;
            }

            _reconnectAttempt = attempt;
            SetState(State.Reconnecting);

            string username = SessionAccount();
            string? password = username.Length == 0 ? null : WindowsCredentialStore.LoadPassword(username);
            if (string.IsNullOrEmpty(password))
            {
                StopReconnecting(L10n.T(L10nKey.MissingCredentials));
                return;
            }

            try
            {
                PortalSession newSession = await _client.LoginAsync(username, password!);
                if (token.IsCancellationRequested || !_shouldMaintainConnection)
                {
                    // Cancelled while the login was in flight: log back out so paid time does not leak.
                    try
                    {
                        await _client.LogoutAsync(newSession);
                    }
                    catch (PortalException)
                    {
                        // Nothing else to do; the session is not tracked locally.
                    }
                    return;
                }

                await PersistOrLogoutAsync(newSession);
                _lastFatalReconnectError = null;
                SetState(State.Connected);
                ScheduleHealthCheck();
                RefreshTimeLeft();
                return;
            }
            catch (PortalException ex)
            {
                if (token.IsCancellationRequested || !_shouldMaintainConnection)
                {
                    return;
                }

                FailureDisposition disposition = ReconnectPolicy.Disposition(ex, attempt);
                if (!disposition.ShouldRetry)
                {
                    StopReconnecting(disposition.Reason ?? ex.Message);
                    return;
                }

                attempt++;
                TimeSpan delay = disposition.Delay;
                if (_disconnectDeadlineUtc is DateTime deadline)
                {
                    TimeSpan untilDeadline = deadline - DateTime.UtcNow;
                    if (untilDeadline < delay)
                    {
                        delay = untilDeadline > TimeSpan.Zero ? untilDeadline : TimeSpan.Zero;
                    }
                }
                await BackoffAsync(delay, token);
            }
        }
    }

    /// <summary>Waits before the next attempt; a wake or network change ends the wait early.</summary>
    private async Task BackoffAsync(TimeSpan delay, CancellationToken token)
    {
        if (delay <= TimeSpan.Zero || token.IsCancellationRequested)
        {
            return;
        }

        using var backoff = CancellationTokenSource.CreateLinkedTokenSource(token);
        _backoffCts = backoff;
        try
        {
            await Task.Delay(delay, backoff.Token);
        }
        catch (OperationCanceledException)
        {
            // Retry now (network event) or stop (the loop checks its own token).
        }
        finally
        {
            if (ReferenceEquals(_backoffCts, backoff))
            {
                _backoffCts = null;
            }
        }
    }

    private void StopReconnecting(string reason)
    {
        _shouldMaintainConnection = false;
        _lastFatalReconnectError = reason;
        ClearSession();
        NotifyFatalReconnectFailure(reason);
    }

    private void CancelPendingReconnect()
    {
        _reconnectCts?.Cancel();
        _reconnectCts = null;
    }

    private void NotifyFatalReconnectFailure(string reason)
    {
        _notifyIcon.ShowBalloonTip(10000, L10n.T(L10nKey.ReconnectFailedTitle), reason, ToolTipIcon.Warning);
    }

    private void ClearSession()
    {
        // Remember whose session this was before its tokens are dropped.
        _sessionAccount ??= _store.Session?.Username;
        _store.Session = null;
        _disconnectDeadlineUtc = null;
        _healthTimer.Stop();
        _timeLeft = null;
        SetState(State.Disconnected);
    }

    // System events (raised off the UI thread)

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _ui.Post(_ => RestartSettleTimer(), null);
        }
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) =>
        _ui.Post(_ => RestartSettleTimer(), null);

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        _ui.Post(
            _ =>
            {
                if (!_disposed)
                {
                    // Windows theme or DPI may have changed: rebuild themed surfaces lazily.
                    _icons.Reset();
                    Theme.Refresh();
                    if (_flyout is { Visible: false })
                    {
                        _flyout.Dispose();
                        _flyout = null;
                    }
                    UpdateTray();
                }
            },
            null);

    private void RestartSettleTimer()
    {
        if (_disposed)
        {
            return;
        }
        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void OnNetworkSettled()
    {
        _settleTimer.Stop();
        if (!_shouldMaintainConnection || !_store.AutoReconnect)
        {
            return;
        }
        if (_state == State.Connected)
        {
            PerformHealthCheck();
        }
        else if (_state == State.Reconnecting)
        {
            _backoffCts?.Cancel();
        }
    }

    // Tray presentation

    private void OnTick()
    {
        if (DisconnectDeadlinePassed())
        {
            _disconnectDeadlineUtc = null;
            if (_state == State.Connected)
            {
                Disconnect();
            }
            else if (_state == State.Reconnecting)
            {
                CancelReconnect();
            }
        }

        UpdateTray();
        if (_menu.Visible)
        {
            if (_statusItem != null)
            {
                _statusItem.Text = Escape(StatusLine());
            }
            if (_timerItem != null)
            {
                _timerItem.Text = DisconnectTimerTitle();
            }
        }
    }

    private void SetState(State state)
    {
        bool changed = _state != state;
        _state = state;
        UpdateTray();
        if (changed && _menu.Visible)
        {
            // The open menu shows actions of the previous state.
            _menu.Close();
        }
    }

    private void UpdateTray()
    {
        if (_disposed)
        {
            return;
        }

        TrayIconKind kind = _state switch
        {
            State.Connected => TrayIconKind.Connected,
            State.Disconnected => TrayIconKind.Disconnected,
            _ => TrayIconKind.Busy,
        };
        System.Drawing.Icon icon = _icons.Get(kind);
        if (!ReferenceEquals(_notifyIcon.Icon, icon))
        {
            _notifyIcon.Icon = icon;
        }

        string text = AppName + " — " + StatusLine();
        if (text.Length > MaxTooltipLength)
        {
            text = text.Substring(0, MaxTooltipLength);
        }
        if (_notifyIcon.Text != text)
        {
            _notifyIcon.Text = text;
        }

        if (_flyout is { IsDisposed: false, Visible: true })
        {
            _flyout.Render(BuildFlyoutModel());
        }
    }
}
