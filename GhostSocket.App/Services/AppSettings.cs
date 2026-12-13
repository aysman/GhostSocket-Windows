using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GhostSocket.App.Services;

public sealed class ExternalToolEntry
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
}

public sealed class AppSettingsData
{
    // Appearance
    public int UiFontSize { get; set; } = 13;
    public int TerminalFontSize { get; set; } = 16;
    public string TerminalTheme { get; set; } = "Dracula";
    public bool NetworkCliSyntaxHighlighting { get; set; } = true;
    public string CursorBlink { get; set; } = "Medium";
    public int TerminalScrollback { get; set; } = 10000;
    public bool UpdateTabTitleFromTerminal { get; set; } = true;

    public bool SendKeystrokesAsKeyPositionsRdp { get; set; } = true;
    public string ScaledRdpImage { get; set; } = "Automatic";
    public bool CtrlWClosesTab { get; set; } = true;
    public int RowHeight { get; set; } = 22;
    public bool ShowProtocolTypeInList { get; set; } = false;
    public bool LivePreviewOnTabHover { get; set; } = false;
    public bool CloseTabOnDisconnectRdp { get; set; } = false;
    public bool ReopenLastConnectionsOnLaunch { get; set; } = true;

    public string SaveChangesAutomatically { get; set; } = "Every 5 min";
    public int BackupCopiesToKeep { get; set; } = 10;
    public bool ReopenSameConfigFilesOnLaunch { get; set; } = true;
    public bool ShowWhatsNewAfterUpdate { get; set; } = true;
    public bool ShowPasswordInClearInStatusBar { get; set; } = false;

    public string SharedFolderRdp { get; set; } = "";
    public bool DiagnosticLoggingRdp { get; set; } = false;

    // External tools (macros: %Host% %Username% %Port% %Password% %Domain% %Name%)
    public List<ExternalToolEntry> ExternalTools { get; set; } = new()
    {
        new ExternalToolEntry { Name = "Ping", Command = "ping -n 5 %Host%" },
        new ExternalToolEntry { Name = "Traceroute", Command = "tracert %Host%" },
        new ExternalToolEntry { Name = "Open in browser", Command = "start http://%Host%" }
    };

    // Language
    public string InterfaceLanguage { get; set; } = "System";
}

public static class AppSettingsStore
{
    private static readonly string SettingsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GhostSocket");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public static AppSettingsData Current { get; private set; } = Load();

    public static AppSettingsData Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var data = JsonSerializer.Deserialize<AppSettingsData>(json);
                if (data is not null)
                {
                    if (data.ExternalTools is null || data.ExternalTools.Count == 0)
                    {
                        data.ExternalTools = new AppSettingsData().ExternalTools;
                    }
                    Current = data;
                    return data;
                }
            }
        }
        catch { }
        Current = new AppSettingsData();
        return Current;
    }

    public static void Save(AppSettingsData data)
    {
        Current = data;
        Directory.CreateDirectory(SettingsDir);
        string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }
}
