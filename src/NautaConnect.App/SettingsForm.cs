using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

/// <summary>Credentials, language, start with Windows and auto-reconnect preferences.</summary>
internal sealed class SettingsForm : Form
{
    private const int EmSetCueBanner = 0x1501;

    private readonly SessionStore _store;
    private readonly TextBox _username = new() { Width = 230 };
    private readonly TextBox _password = new() { Width = 230, UseSystemPasswordChar = true };
    private readonly ComboBox _language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly CheckBox _startWithWindows = new() { AutoSize = true };
    private readonly CheckBox _autoReconnect = new() { AutoSize = true };
    private readonly Label _intervalLabel = new() { AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly ComboBox _interval = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);

    public SettingsForm(SessionStore store)
    {
        _store = store;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        Text = L10n.T(L10nKey.SettingsTitle);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        _startWithWindows.Text = L10n.T(L10nKey.LaunchAtLogin);
        _autoReconnect.Text = L10n.T(L10nKey.AutoReconnect);
        _autoReconnect.CheckedChanged += (_, _) => UpdateIntervalState();
        _intervalLabel.Text = L10n.T(L10nKey.AutoReconnectInterval);
        _language.Items.AddRange(LanguageExtensions.All.Select(l => (object)l.DisplayName()).ToArray());
        _interval.Items.AddRange(ReconnectPolicy.SupportedIntervals.Select(s => (object)FormatInterval(s)).ToArray());

        var save = new Button
        {
            Text = L10n.T(L10nKey.Save),
            AutoSize = true,
            MinimumSize = new Size(88, 27),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(3, 10, 3, 0),
        };
        save.Click += (_, _) => Save();
        AcceptButton = save;

        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        AddRow(grid, RowLabel(L10n.T(L10nKey.UsernameLabel)), _username);
        AddRow(grid, RowLabel(L10n.T(L10nKey.PasswordLabel)), _password);
        AddRow(grid, RowLabel(L10n.T(L10nKey.LanguageLabel)), _language);
        AddRow(grid, null, _startWithWindows);
        AddRow(grid, null, _autoReconnect);
        AddRow(grid, _intervalLabel, _interval);
        AddRow(grid, null, save);

        Controls.Add(grid);
        ResumeLayout(false);
        PerformLayout();

        LoadValues();
    }

    /// <summary>Raised after the settings were stored.</summary>
    public event EventHandler? Saved;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyPasswordHint();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Do not keep the typed password around in a closed window.
        _password.Clear();
        base.OnFormClosed(e);
    }

    private static Label RowLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Right,
    };

    private static void AddRow(TableLayoutPanel grid, Control? label, Control field)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (label != null)
        {
            grid.Controls.Add(label, 0, row);
        }
        if (field.Anchor == (AnchorStyles.Top | AnchorStyles.Left))
        {
            field.Anchor = AnchorStyles.Left;
        }
        if (field.Margin == new Padding(3))
        {
            field.Margin = new Padding(3, 5, 3, 5);
        }
        grid.Controls.Add(field, 1, row);
    }

    private static string FormatInterval(int seconds) =>
        seconds < 60
            ? seconds + " " + L10n.T(L10nKey.SecondsShort)
            : seconds / 60 + " " + L10n.T(L10nKey.MinutesUnit);

    private void LoadValues()
    {
        _username.Text = _store.Username;
        _language.SelectedIndex = Math.Max(0, LanguageExtensions.All.ToList().IndexOf(_store.Language));
        _startWithWindows.Checked = StartupRegistration.IsEnabled;
        _autoReconnect.Checked = _store.AutoReconnect;
        int intervalIndex = ReconnectPolicy.SupportedIntervals.ToList().IndexOf(_store.AutoReconnectIntervalSeconds);
        _interval.SelectedIndex = intervalIndex >= 0 ? intervalIndex : 1;
        UpdateIntervalState();
    }

    /// <summary>
    /// The stored password is never loaded into the window; a placeholder shows
    /// that one exists, and leaving the field empty keeps it.
    /// </summary>
    private void ApplyPasswordHint()
    {
        string username = _store.Username;
        bool hasStoredPassword = username.Length > 0 && WindowsCredentialStore.LoadPassword(username) != null;
        SendMessage(_password.Handle, EmSetCueBanner, (IntPtr)1, hasStoredPassword ? "••••••••" : string.Empty);
        SendMessage(_username.Handle, EmSetCueBanner, (IntPtr)1, "usuario@nauta.com.cu");
    }

    private void UpdateIntervalState()
    {
        _interval.Enabled = _autoReconnect.Checked;
        _intervalLabel.Enabled = _autoReconnect.Checked;
    }

    private void Save()
    {
        string username = _username.Text.Trim();
        try
        {
            _store.Username = username;
            if (username.Length > 0 && _password.Text.Length > 0
                && !WindowsCredentialStore.SavePassword(username, _password.Text))
            {
                Dialogs.ShowError("Windows Credential Manager: " + new System.ComponentModel.Win32Exception().Message);
                return;
            }

            Language language = LanguageExtensions.All[Math.Max(0, _language.SelectedIndex)];
            _store.Language = language;
            L10n.Language = language;
            _store.AutoReconnect = _autoReconnect.Checked;
            if (_interval.SelectedIndex >= 0 && _interval.SelectedIndex < ReconnectPolicy.SupportedIntervals.Count)
            {
                _store.AutoReconnectIntervalSeconds = ReconnectPolicy.SupportedIntervals[_interval.SelectedIndex];
            }
            StartupRegistration.SetEnabled(_startWithWindows.Checked);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is System.IO.IOException)
        {
            Dialogs.ShowError(ex.Message);
            return;
        }

        Saved?.Invoke(this, EventArgs.Empty);

        // The language may have changed; the window is rebuilt the next time it opens.
        Close();
    }
}
