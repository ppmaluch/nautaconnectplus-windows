using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NautaConnect.App;

internal enum TrayIconKind
{
    Disconnected,
    Busy,
    Connected,
}

/// <summary>Tray icons per connection state, tinted for the current taskbar theme.</summary>
internal sealed class TrayIcons : IDisposable
{
    private readonly Dictionary<TrayIconKind, Icon> _cache = new();

    public Icon Get(TrayIconKind kind)
    {
        if (!_cache.TryGetValue(kind, out Icon? icon))
        {
            icon = GlyphIcon.CreateIcon(SystemInformation.SmallIconSize.Width, ColorFor(kind, IsTaskbarLight()));
            _cache[kind] = icon;
        }
        return icon;
    }

    /// <summary>Drops cached icons after a theme or DPI change.</summary>
    public void Reset()
    {
        foreach (Icon icon in _cache.Values)
        {
            icon.Dispose();
        }
        _cache.Clear();
    }

    public void Dispose() => Reset();

    private static Color ColorFor(TrayIconKind kind, bool lightTaskbar)
    {
        Color foreground = lightTaskbar ? Color.FromArgb(32, 32, 32) : Color.White;
        return kind switch
        {
            TrayIconKind.Connected => foreground,
            TrayIconKind.Busy => Color.FromArgb(255, 170, 0),
            // Dimmed, like a disabled menu bar item.
            _ => Color.FromArgb(115, foreground),
        };
    }

    private static bool IsTaskbarLight()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }
}
