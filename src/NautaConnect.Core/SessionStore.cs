using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;

namespace NautaConnect.Core;

/// <summary>Flat string storage behind <see cref="SessionStore"/>.</summary>
public interface IKeyValueStore
{
    string? GetString(string key);
    void SetString(string key, string value);
    void Remove(string key);
}

/// <summary>Per-user settings under HKEY_CURRENT_USER\Software\NautaConnectPlus.</summary>
public sealed class RegistryKeyValueStore : IKeyValueStore
{
    private const string KeyPath = @"Software\NautaConnectPlus";

    public string? GetString(string key)
    {
        using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(KeyPath);
        return registryKey?.GetValue(key) as string;
    }

    public void SetString(string key, string value)
    {
        using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey(KeyPath);
        registryKey.SetValue(key, value, RegistryValueKind.String);
    }

    public void Remove(string key)
    {
        using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        registryKey?.DeleteValue(key, throwOnMissingValue: false);
    }
}

public sealed class InMemoryKeyValueStore : IKeyValueStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? GetString(string key) => _values.TryGetValue(key, out string? value) ? value : null;

    public void SetString(string key, string value) => _values[key] = value;

    public void Remove(string key) => _values.Remove(key);
}

/// <summary>
/// Persists everything except the password (that lives in Windows Credential Manager).
/// Keeping the session on disk is what makes logout survive app restarts.
/// </summary>
public sealed class SessionStore
{
    private const string SessionUsername = "session.username";
    private const string SessionCsrfhw = "session.csrfhw";
    private const string SessionWlanUserIp = "session.wlanuserip";
    private const string SessionUuid = "session.uuid";
    private const string SessionLoginUtc = "session.loginUtc";
    private const string UsernameKey = "username";
    private const string AccountsKey = "accounts";
    private const string LanguageKey = "language";
    private const string AutoReconnectKey = "autoReconnect";
    private const string AutoReconnectIntervalKey = "autoReconnectIntervalSeconds";

    private static readonly string[] SessionKeys =
    {
        SessionUsername, SessionCsrfhw, SessionWlanUserIp, SessionUuid, SessionLoginUtc,
    };

    private readonly IKeyValueStore _store;

    public SessionStore(IKeyValueStore store)
    {
        _store = store;
    }

    public static SessionStore Default { get; } = new(new RegistryKeyValueStore());

    public PortalSession? Session
    {
        get
        {
            string? username = _store.GetString(SessionUsername);
            string? csrfhw = _store.GetString(SessionCsrfhw);
            string? ip = _store.GetString(SessionWlanUserIp);
            string? uuid = _store.GetString(SessionUuid);
            string? login = _store.GetString(SessionLoginUtc);
            if (username == null || csrfhw == null || ip == null || uuid == null || login == null)
            {
                return null;
            }
            if (!DateTime.TryParse(login, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime loginUtc))
            {
                return null;
            }
            return new PortalSession(username, csrfhw, ip, uuid, loginUtc.ToUniversalTime());
        }
        set
        {
            if (value == null)
            {
                foreach (string key in SessionKeys)
                {
                    _store.Remove(key);
                }
                return;
            }
            _store.SetString(SessionUsername, value.Username);
            _store.SetString(SessionCsrfhw, value.Csrfhw);
            _store.SetString(SessionWlanUserIp, value.WlanUserIp);
            _store.SetString(SessionUuid, value.AttributeUuid);
            _store.SetString(SessionLoginUtc, value.LoginUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// The account used to connect: one of <see cref="Accounts"/>, or empty when there is none.
    /// Setting it saves the account if it is new.
    /// </summary>
    public string Username
    {
        get => _store.GetString(UsernameKey) ?? string.Empty;
        set
        {
            string name = (value ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                _store.SetString(UsernameKey, string.Empty);
                return;
            }
            if (FindAccount(name) != null || AddAccount(name))
            {
                SelectAccount(name);
            }
        }
    }

    /// <summary>
    /// Saved account names in the order they were added. Passwords are not here:
    /// each one lives in Windows Credential Manager under its account name.
    /// </summary>
    public IReadOnlyList<string> Accounts
    {
        get
        {
            string? stored = _store.GetString(AccountsKey);
            if (stored == null)
            {
                // Versions before the account list kept a single username.
                string single = Username;
                return IsValidAccountName(single) ? new[] { single } : Array.Empty<string>();
            }
            return stored
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(IsValidAccountName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>A username the portal can take and the list can hold: not empty, no spaces or control characters.</summary>
    public static bool IsValidAccountName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name!.Length <= 128
        && !name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>The saved spelling of an account, compared without case; null when it is not saved.</summary>
    public string? FindAccount(string name)
    {
        string wanted = (name ?? string.Empty).Trim();
        return Accounts.FirstOrDefault(a => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Saves a new account. The first account saved becomes the selected one.</summary>
    public bool AddAccount(string name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (!IsValidAccountName(trimmed) || FindAccount(trimmed) != null)
        {
            return false;
        }

        List<string> accounts = Accounts.ToList();
        accounts.Add(trimmed);
        WriteAccounts(accounts);
        if (FindAccount(Username) == null)
        {
            _store.SetString(UsernameKey, accounts[0]);
        }
        return true;
    }

    /// <summary>Chooses which saved account connects next.</summary>
    public bool SelectAccount(string name)
    {
        string? saved = FindAccount(name);
        if (saved == null)
        {
            return false;
        }
        _store.SetString(UsernameKey, saved);
        return true;
    }

    /// <summary>Forgets an account. If it was the selected one, the first remaining account is selected.</summary>
    public bool RemoveAccount(string name)
    {
        string? saved = FindAccount(name);
        if (saved == null)
        {
            return false;
        }

        List<string> accounts = Accounts.Where(a => a != saved).ToList();
        WriteAccounts(accounts);
        if (string.Equals(Username, saved, StringComparison.OrdinalIgnoreCase))
        {
            _store.SetString(UsernameKey, accounts.Count > 0 ? accounts[0] : string.Empty);
        }
        return true;
    }

    private void WriteAccounts(IEnumerable<string> accounts) =>
        _store.SetString(AccountsKey, string.Join("\n", accounts));

    public Language Language
    {
        get => LanguageExtensions.FromCode(_store.GetString(LanguageKey)) ?? LanguageExtensions.SystemLanguage;
        set => _store.SetString(LanguageKey, value.Code());
    }

    public bool AutoReconnect
    {
        get => _store.GetString(AutoReconnectKey) == "1";
        set => _store.SetString(AutoReconnectKey, value ? "1" : "0");
    }

    public int AutoReconnectIntervalSeconds
    {
        get
        {
            bool parsed = int.TryParse(
                _store.GetString(AutoReconnectIntervalKey),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int stored);
            return parsed && ReconnectPolicy.SupportedIntervals.Contains(stored)
                ? stored
                : ReconnectPolicy.DefaultIntervalSeconds;
        }
        set
        {
            int valid = ReconnectPolicy.SupportedIntervals.Contains(value) ? value : ReconnectPolicy.DefaultIntervalSeconds;
            _store.SetString(AutoReconnectIntervalKey, valid.ToString(CultureInfo.InvariantCulture));
        }
    }
}
