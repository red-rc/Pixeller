using Avalonia.Platform;
using Avalonia.Threading;
using Pixeller.AppServices.Serialization;
using Pixeller.AppServices.Shell;
using Pixeller.AppServices.Theme;
using Pixeller.Models.Dock;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pixeller.AppServices;

public static class ResourceManager
{
    public const string AppVersion = "0.4.5";

    /// <summary>
    /// Enables the single on-canvas FPS overlay. Debug builds turn it on;
    /// release builds stay quiet unless the PIXELLER_DEVELOPER_MODE
    /// environment variable is "1" or "true".
    /// </summary>
    public static bool DeveloperMode { get; } = ResolveDeveloperMode();

    private static bool ResolveDeveloperMode()
    {
        #if DEBUG
            return true;
        #else
            var value = Environment.GetEnvironmentVariable("PIXELLER_DEVELOPER_MODE");
            return string.Equals(value, "1", StringComparison.Ordinal)
                || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        #endif
    }

    public static readonly string SettingsPath = ResolveSettingsPath();
    public static readonly string ThemesPath = Path.Combine(AppContext.BaseDirectory, "Styles", "themes.json");

    private static string ResolveSettingsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrEmpty(appData)
            ? Path.Combine(AppContext.BaseDirectory, "settings.json")
            : Path.Combine(appData, "Pixeller", "settings.json");
    }

    public static List<PanelLayout> DefaultLayout { get; } =
    [
        new() { Name = "OptionsPanel", Row = 0, Col = 0 },
        new() { Name = "LayerPanel",   Row = 1, Col = 2 },
        new() { Name = "Toolbar",      Row = 1, Col = 0 },
        new() { Name = "CanvasPanel",  Row = 1, Col = 1 }
    ];

    public static BaseTheme[] ThemeOptions { get; private set; } = [];
    public static Dictionary<string, string> LanguageOptions { get; private set; } = [];

    public static readonly Dictionary<string, string> LanguageNames = new()
    {
        { "en", "English" },
        { "es", "Español" },
        { "fr", "Français" },
        { "de", "Deutsch" },
        { "it", "Italiano" },
        { "pt-PT", "Português (Portugal)" },
        { "pt-BR", "Português (Brasil)" },
        { "zh-CN", "简体中文" },
        { "zh-TW", "繁體中文" },
        { "ja", "日本語" },
        { "uk", "Українська" },
        { "ko", "한국어" },
        { "pl", "Polski" },
        { "tr", "Türkçe" },
        { "nl", "Nederlands" },
        { "cs", "Čeština" },
        { "ar", "العربية" },
        { "sv", "Svenska" },
        { "id", "Bahasa Indonesia" },
        { "hi", "हिन्दी" },
        { "vi", "Tiếng Việt" }
    };

    public static void Initialize()
    {
        List<BaseTheme> themes;

        ThemeData[]? loadedData;
        try { loadedData = JsonService.Load(ThemesPath, AppJsonContext.Default.ThemeDataArray); }
        catch { loadedData = null; }

        if (loadedData is null || loadedData.Length == 0)
        {
            themes = [DefaultThemes.CreateDark(), DefaultThemes.CreateLight(),
                DefaultThemes.CreateGray(), DefaultThemes.CreateSystem()];

            var toSave = themes.Select(ThemeSerializer.ToData).ToArray();
            try { JsonService.Save(toSave, ThemesPath, AppJsonContext.Default.ThemeDataArray); }
            catch (Exception ex)
            {
                Dispatcher.UIThread.InvokeAsync(async () => await ActionService.ShowError(ex.Message));
            }
        }
        else
        {
            themes = [];
            foreach (var data in loadedData)
            {
                var theme = new BaseTheme();
                ThemeSerializer.ApplyData(theme, data);
                themes.Add(theme);
            }
        }

        ThemeOptions = [.. themes];

        var langKeys = AssetLoader.GetAssets(new Uri("avares://Pixeller.Core/Localization/"), null)
            .Select(uri => Path.GetFileNameWithoutExtension(uri.AbsolutePath))
            .Where(LanguageNames.ContainsKey)
            .ToList();

        LanguageOptions = langKeys.ToDictionary(x => x, y => LanguageNames[y]);
    }
}