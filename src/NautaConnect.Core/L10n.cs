using System;
using System.Collections.Generic;
using System.Globalization;

namespace NautaConnect.Core;

public enum Language
{
    English,
    Spanish,
}

public static class LanguageExtensions
{
    public static readonly IReadOnlyList<Language> All = new[] { Language.English, Language.Spanish };

    /// <summary>Follows the Windows display language.</summary>
    public static Language SystemLanguage =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? Language.Spanish : Language.English;

    public static string Code(this Language language) => language == Language.Spanish ? "es" : "en";

    public static string DisplayName(this Language language) => language == Language.Spanish ? "Español" : "English";

    public static Language? FromCode(string? code) => code switch
    {
        "en" => Language.English,
        "es" => Language.Spanish,
        _ => null,
    };
}

public enum L10nKey
{
    StatusConnected,
    StatusDisconnected,
    StatusWorking,
    StatusReconnecting,
    Connect,
    Disconnect,
    TimeLeft,
    RefreshTimeLeft,
    Settings,
    Quit,
    SettingsTitle,
    UsernameLabel,
    PasswordLabel,
    LanguageLabel,
    LaunchAtLogin,
    Save,
    ErrorTitle,
    MissingCredentials,
    DiscardSession,
    KeepSession,
    DisconnectTimer,
    DisconnectIn,
    CancelTimer,
    CustomTimer,
    CustomTimerTitle,
    CustomTimerPrompt,
    CustomTimerInvalid,
    StartTimer,
    Cancel,
    MinutesUnit,
    HourUnit,
    HoursUnit,
    AutoReconnect,
    AutoReconnectInterval,
    SecondsShort,
    CancelReconnect,
    ReconnectFailedTitle,
    ErrorPortalUnreachable,
    ErrorMissingToken,
    ErrorLogoutFailed,
    ErrorBadResponse,
    PasswordNotSaved,
    SessionTime,
    ConnectHint,
    Ok,
    Exit,
    Accounts,
    Account,
    AddAccount,
    NoAccounts,
    ChangePassword,
    RemoveAccount,
    RemoveAccountConfirm,
    Remove,
    ManageAccounts,
    AccountInvalid,
    AccountInUse,
    DisconnectAndRemove,
}

/// <summary>
/// In-code bilingual string table. A unit test checks that every key has both
/// translations, so a missing string fails the build pipeline, not the user.
/// </summary>
public static class L10n
{
    public static Language Language { get; set; } = Language.English;

    public static string T(L10nKey key) => T(key, Language);

    public static string T(L10nKey key, Language language)
    {
        Dictionary<L10nKey, string> table = language == Language.Spanish ? Spanish : English;
        return table.TryGetValue(key, out string? value) ? value : key.ToString();
    }

    internal static bool HasTranslation(L10nKey key, Language language) =>
        (language == Language.Spanish ? Spanish : English).ContainsKey(key);

    private static readonly Dictionary<L10nKey, string> English = new()
    {
        [L10nKey.StatusConnected] = "Connected",
        [L10nKey.StatusDisconnected] = "Disconnected",
        [L10nKey.StatusWorking] = "Working…",
        [L10nKey.StatusReconnecting] = "Reconnecting…",
        [L10nKey.Connect] = "Connect",
        [L10nKey.Disconnect] = "Disconnect",
        [L10nKey.TimeLeft] = "Time left",
        [L10nKey.RefreshTimeLeft] = "Refresh time left",
        [L10nKey.Settings] = "Settings…",
        [L10nKey.Quit] = "Exit NautaConnectPlus",
        [L10nKey.SettingsTitle] = "NautaConnectPlus Settings",
        [L10nKey.UsernameLabel] = "Username:",
        [L10nKey.PasswordLabel] = "Password:",
        [L10nKey.LanguageLabel] = "Language:",
        [L10nKey.LaunchAtLogin] = "Start with Windows",
        [L10nKey.Save] = "Save",
        [L10nKey.ErrorTitle] = "NautaConnectPlus",
        [L10nKey.MissingCredentials] = "Add a Nauta account in Settings first.",
        [L10nKey.DiscardSession] = "Discard local session",
        [L10nKey.KeepSession] = "Keep session",
        [L10nKey.DisconnectTimer] = "Disconnect timer",
        [L10nKey.DisconnectIn] = "Disconnect in",
        [L10nKey.CancelTimer] = "Cancel timer",
        [L10nKey.CustomTimer] = "Custom…",
        [L10nKey.CustomTimerTitle] = "Disconnect Timer",
        [L10nKey.CustomTimerPrompt] = "Disconnect automatically after:",
        [L10nKey.CustomTimerInvalid] = "Enter a valid duration greater than 0.",
        [L10nKey.StartTimer] = "Start",
        [L10nKey.Cancel] = "Cancel",
        [L10nKey.MinutesUnit] = "min",
        [L10nKey.HourUnit] = "hour",
        [L10nKey.HoursUnit] = "hours",
        [L10nKey.AutoReconnect] = "Auto-reconnect",
        [L10nKey.AutoReconnectInterval] = "Check every:",
        [L10nKey.SecondsShort] = "s",
        [L10nKey.CancelReconnect] = "Cancel reconnection",
        [L10nKey.ReconnectFailedTitle] = "Auto-reconnect stopped",
        [L10nKey.ErrorPortalUnreachable] = "The ETECSA portal is not reachable. Are you on a Nauta network?",
        [L10nKey.ErrorMissingToken] = "Could not find '{0}' in the portal page.",
        [L10nKey.ErrorLogoutFailed] = "The portal did not confirm the logout.",
        [L10nKey.ErrorBadResponse] = "Unexpected response from the portal.",
        [L10nKey.PasswordNotSaved] = "The password could not be saved to Windows Credential Manager.",
        [L10nKey.SessionTime] = "Session time",
        [L10nKey.ConnectHint] = "Connect to start a session.",
        [L10nKey.Ok] = "OK",
        [L10nKey.Exit] = "Exit",
        [L10nKey.Accounts] = "Accounts",
        [L10nKey.Account] = "Account",
        [L10nKey.AddAccount] = "Add account",
        [L10nKey.NoAccounts] = "No accounts yet. Add one to connect.",
        [L10nKey.ChangePassword] = "Change password",
        [L10nKey.RemoveAccount] = "Remove account",
        [L10nKey.RemoveAccountConfirm] = "Remove {0}? Its saved password is deleted from this computer.",
        [L10nKey.Remove] = "Remove",
        [L10nKey.ManageAccounts] = "Manage accounts…",
        [L10nKey.AccountInvalid] = "Enter a username without spaces and a password.",
        [L10nKey.AccountInUse] = "{0} is in use by the current session. Disconnect first, then remove it.",
        [L10nKey.DisconnectAndRemove] = "Disconnect now and remove",
    };

    private static readonly Dictionary<L10nKey, string> Spanish = new()
    {
        [L10nKey.StatusConnected] = "Conectado",
        [L10nKey.StatusDisconnected] = "Desconectado",
        [L10nKey.StatusWorking] = "Procesando…",
        [L10nKey.StatusReconnecting] = "Reconectando…",
        [L10nKey.Connect] = "Conectar",
        [L10nKey.Disconnect] = "Desconectar",
        [L10nKey.TimeLeft] = "Tiempo disponible",
        [L10nKey.RefreshTimeLeft] = "Actualizar tiempo disponible",
        [L10nKey.Settings] = "Ajustes…",
        [L10nKey.Quit] = "Salir de NautaConnectPlus",
        [L10nKey.SettingsTitle] = "Ajustes de NautaConnectPlus",
        [L10nKey.UsernameLabel] = "Usuario:",
        [L10nKey.PasswordLabel] = "Contraseña:",
        [L10nKey.LanguageLabel] = "Idioma:",
        [L10nKey.LaunchAtLogin] = "Abrir al iniciar Windows",
        [L10nKey.Save] = "Guardar",
        [L10nKey.ErrorTitle] = "NautaConnectPlus",
        [L10nKey.MissingCredentials] = "Primero añade una cuenta de Nauta en Ajustes.",
        [L10nKey.DiscardSession] = "Descartar sesión local",
        [L10nKey.KeepSession] = "Mantener sesión",
        [L10nKey.DisconnectTimer] = "Temporizador de desconexión",
        [L10nKey.DisconnectIn] = "Desconectar en",
        [L10nKey.CancelTimer] = "Cancelar temporizador",
        [L10nKey.CustomTimer] = "Personalizado…",
        [L10nKey.CustomTimerTitle] = "Temporizador de desconexión",
        [L10nKey.CustomTimerPrompt] = "Desconectar automáticamente después de:",
        [L10nKey.CustomTimerInvalid] = "Introduce una duración válida mayor que 0.",
        [L10nKey.StartTimer] = "Iniciar",
        [L10nKey.Cancel] = "Cancelar",
        [L10nKey.MinutesUnit] = "min",
        [L10nKey.HourUnit] = "hora",
        [L10nKey.HoursUnit] = "horas",
        [L10nKey.AutoReconnect] = "Reconectar automáticamente",
        [L10nKey.AutoReconnectInterval] = "Comprobar cada:",
        [L10nKey.SecondsShort] = "s",
        [L10nKey.CancelReconnect] = "Cancelar reconexión",
        [L10nKey.ReconnectFailedTitle] = "Reconexión automática detenida",
        [L10nKey.ErrorPortalUnreachable] = "No se puede acceder al portal de ETECSA. ¿Estás en una red Nauta?",
        [L10nKey.ErrorMissingToken] = "No se encontró '{0}' en la página del portal.",
        [L10nKey.ErrorLogoutFailed] = "El portal no confirmó la desconexión.",
        [L10nKey.ErrorBadResponse] = "Respuesta inesperada del portal.",
        [L10nKey.PasswordNotSaved] = "No se pudo guardar la contraseña en el Administrador de credenciales de Windows.",
        [L10nKey.SessionTime] = "Tiempo de sesión",
        [L10nKey.ConnectHint] = "Conéctate para iniciar una sesión.",
        [L10nKey.Ok] = "Aceptar",
        [L10nKey.Exit] = "Salir",
        [L10nKey.Accounts] = "Cuentas",
        [L10nKey.Account] = "Cuenta",
        [L10nKey.AddAccount] = "Añadir cuenta",
        [L10nKey.NoAccounts] = "Aún no hay cuentas. Añade una para conectarte.",
        [L10nKey.ChangePassword] = "Cambiar contraseña",
        [L10nKey.RemoveAccount] = "Quitar cuenta",
        [L10nKey.RemoveAccountConfirm] = "¿Quitar {0}? Su contraseña guardada se borra de este equipo.",
        [L10nKey.Remove] = "Quitar",
        [L10nKey.ManageAccounts] = "Administrar cuentas…",
        [L10nKey.AccountInvalid] = "Escribe un usuario sin espacios y una contraseña.",
        [L10nKey.AccountInUse] = "{0} está en uso por la sesión actual. Desconéctate primero y luego quítala.",
        [L10nKey.DisconnectAndRemove] = "Desconectar ahora y quitar",
    };
}
