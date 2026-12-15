using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using ZenGadgets.Models;

namespace ZenGadgets.Services;

public sealed class ZenSettingsService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "ZenGadgets";

    public string DataDirectory { get; }
    private readonly string _settingsPath;

    public ZenSettings Current { get; private set; } = new();

    public ZenSettingsService()
    {
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ZenGadgets");
        Directory.CreateDirectory(DataDirectory);
        _settingsPath = Path.Combine(DataDirectory, "settings.json");
    }

    public ZenSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<ZenSettings>(json);
                if (loaded != null)
                {
                    loaded.UpdateIntervalMs = Math.Clamp(loaded.UpdateIntervalMs, 500, 5000);
                    loaded.WidgetOpacity = Math.Clamp(loaded.WidgetOpacity, 0.35, 1.0);
                    Current = loaded;
                }
            }
        }
        catch
        {
            Current = new ZenSettings();
        }

        Current.AutoStart = IsAutoStartEnabled();
        return Current;
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch { }
    }

    public bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppRunName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch { return false; }
    }

    public void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return;

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(AppRunName, $"\"{exePath}\" --minimized");
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }

            Current.AutoStart = enable;
            Save();
        }
        catch { }
    }
}
