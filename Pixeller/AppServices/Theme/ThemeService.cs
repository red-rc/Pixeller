using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Pixeller.Helpers;
using System;
using System.Collections.Generic;
using ColorHelper = Pixeller.Helpers.ColorHelper;

namespace Pixeller.AppServices.Theme;

public class ThemeData
{
    public string Name { get; set; } = "";
    public string Variant { get; set; } = "";
    public Dictionary<string, string> Colors { get; set; } = [];
    public string AppFontSource { get; set; } = ""; 
    public string AppFontFamilyName { get; set; } = "";
    public string HeadingFontSource { get; set; } = "";
    public string HeadingFontFamilyName { get; set; } = "";
}

public class BaseTheme
{
    public string Name { get; set; } = "";
    public ThemeVariant Variant { get; set; } = ThemeVariant.Dark;
    public ThemeData Resources { get; } = new();

    public void Apply()
    {
        if (Application.Current is null)
            throw new InvalidOperationException(LocalizationService.Get("ApplicationCurrentNull"));

        ThemeHelper.ApplyFromHexDict(Application.Current.Resources, Resources.Colors);
        ThemeHelper.ApplyFonts(Application.Current.Resources, Resources.AppFontSource, 
            Resources.AppFontFamilyName, Resources.HeadingFontSource, Resources.HeadingFontFamilyName);

        ApplyDerived();

        if (Variant == ThemeVariant.Dark) SetDarkIcons();
        else SetLightIcons();

        Application.Current.RequestedThemeVariant = Variant;
    }

    public void ApplyDerived()
    {
        var resources = Application.Current!.Resources;

        resources["MenuFlyoutItemBackgroundPointerOver"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["UiColor"]));
        resources["MenuFlyoutItemBackgroundPressed"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["UiColor"]));
        resources["MenuFlyoutPresenterBackground"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["TertiaryBackgroundColor"]));

        resources["ThemeBorderHighBrush"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["BorderColor"]));
        resources["ThemeBackgroundBrush"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["UiColor"]));
        resources["ThemeBorderMidBrush"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["ShadowColor"]));
        resources["ThemeBorderLowBrush"] = new SolidColorBrush(ColorHelper.HexToColor(Resources.Colors["GrayColor"]));

        resources["CardShadow"] = new BoxShadows(new BoxShadow 
        { 
            OffsetX = 0, 
            OffsetY = 0, 
            Blur = 6, 
            Spread = 2, 
            Color = ColorHelper.HexToColor(Resources.Colors["ShadowColor"])
        });
    }

    public void ChangeAccentColor(string newColor)
    {
        Resources.Colors["PrimaryColor"] = newColor;
        Resources.Colors["PrimaryHoverColor"] = ColorHelper.AdjustBrightness(newColor, 0.2);
        Resources.Colors["PrimaryPressColor"] = ColorHelper.AdjustBrightness(newColor, -0.2);

        if (Application.Current is not null)
        {
            Application.Current.Resources["PrimaryColor"] = Color.Parse(Resources.Colors["PrimaryColor"]);
            Application.Current.Resources["PrimaryHoverColor"] = Color.Parse(Resources.Colors["PrimaryHoverColor"]);
            Application.Current.Resources["PrimaryPressColor"] = Color.Parse(Resources.Colors["PrimaryPressColor"]);
        }
    }

    public void SetDefaults()
    {
        Resources.Colors["PrimaryColor"] = "#1e90ff";
        Resources.Colors["PrimaryHoverColor"] = "#4ba6ff";
        Resources.Colors["PrimaryPressColor"] = "#1873cc";

        Resources.Colors["MenuFlyoutItemBackground"] = "#00ffffff";

        Resources.AppFontSource = "Styles/Fonts/Manrope-Medium.ttf";
        Resources.AppFontFamilyName = "Manrope Medium";
        Resources.HeadingFontSource = "Styles/Fonts/Montserrat-SemiBold.ttf";
        Resources.HeadingFontFamilyName = "Montserrat SemiBold";
    }

    public static void SetDarkIcons()
    {
        var resources = (Application.Current?.Resources)
            ?? throw new InvalidOperationException(LocalizationService.Get("ApplicationCurrentNull"));

        resources["MinimizeIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/WindowButtons/minimize-icon.svg");
        resources["MaximizeIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/WindowButtons/maximize-icon.svg");
        resources["CloseIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/WindowButtons/close-icon.svg");
        resources["CloseIconHover"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/WindowButtons/close-icon.svg");

        resources["PenIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ToolButtons/pen.svg");
        resources["PipetteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ToolButtons/pipette.svg");
        resources["PaintBucketIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ToolButtons/paint-bucket.svg");
        resources["EraserIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ToolButtons/eraser.svg");
        resources["HandIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ToolButtons/hand.svg");

        resources["AddIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/add.svg");
        resources["DeleteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/delete.svg");
        resources["DuplicateIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/duplicate.svg");
        resources["FolderIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/folder.svg");

        resources["ShowIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/show.svg");
        resources["HideIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/hide.svg");
        resources["LockIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/lock.svg");
        resources["UnlockIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/unlock.svg");
        resources["UpIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/up.svg");
        resources["DownIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/LayerButtons/down.svg");

        resources["LinkIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/link.svg");
        resources["CancelIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/cancel.svg");
        resources["RedoIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/redo.svg");
        resources["UndoIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/undo.svg");
        resources["UploadIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/upload.svg");
        resources["CheckMarkIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/checkMark.svg");
        resources["SettingsIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/settings.svg");
        resources["CleanUpIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/UIElements/cleanup.svg");

        resources["SpectrumIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ColorView/spectrum.svg");
        resources["PaletteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ColorView/palette.svg");
        resources["ComponentsIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/ColorView/components.svg");
    }

    public static void SetLightIcons()
    {
        var resources = (Application.Current?.Resources)
            ?? throw new InvalidOperationException(LocalizationService.Get("ApplicationCurrentNull"));

        resources["MinimizeIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/WindowButtons/minimize-icon.svg");
        resources["MaximizeIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/WindowButtons/maximize-icon.svg");
        resources["CloseIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/WindowButtons/close-icon.svg");
        resources["CloseIconHover"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Dark/WindowButtons/close-icon.svg");

        resources["PenIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ToolButtons/pen.svg");
        resources["PipetteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ToolButtons/pipette.svg");
        resources["PaintBucketIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ToolButtons/paint-bucket.svg");
        resources["EraserIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ToolButtons/eraser.svg");
        resources["HandIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ToolButtons/hand.svg");

        resources["AddIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/add.svg");
        resources["DeleteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/delete.svg");
        resources["DuplicateIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/duplicate.svg");
        resources["FolderIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/folder.svg");

        resources["ShowIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/show.svg");
        resources["HideIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/hide.svg");
        resources["LockIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/lock.svg");
        resources["UnlockIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/unlock.svg");
        resources["UpIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/up.svg");
        resources["DownIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/LayerButtons/down.svg");

        resources["LinkIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/link.svg");
        resources["CancelIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/cancel.svg");
        resources["RedoIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/redo.svg");
        resources["UndoIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/undo.svg");
        resources["UploadIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/upload.svg");
        resources["CheckMarkIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/checkMark.svg");
        resources["SettingsIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/settings.svg");
        resources["CleanUpIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/UIElements/cleanup.svg");

        resources["SpectrumIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ColorView/spectrum.svg");
        resources["PaletteIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ColorView/palette.svg");
        resources["ComponentsIcon"] = ThemeHelper.LoadSvgIcon("avares://Pixeller.Core/Assets/Light/ColorView/components.svg");
    }
}

public static class DefaultThemes
{
    public static BaseTheme CreateDark()
    {
        var theme = new BaseTheme { Name = "Dark", Variant = ThemeVariant.Dark };
        theme.SetDefaults();

        theme.Resources.Colors["ForegroundColor"] = "#efefef";
        theme.Resources.Colors["DisabledForegroundColor"] = "#8f8f8f";
        theme.Resources.Colors["BorderColor"] = "#bfbfbf";

        theme.Resources.Colors["BackgroundColor"] = "#1b1b1b";
        theme.Resources.Colors["SecondaryBackgroundColor"] = "#222222";
        theme.Resources.Colors["TertiaryBackgroundColor"] = "#1e1e1e";
        theme.Resources.Colors["BackgroundHoverColor"] = "#484848";
        theme.Resources.Colors["BackgroundPressColor"] = "#141414";

        theme.Resources.Colors["GrayColor"] = "#696969";
        theme.Resources.Colors["GrayHoverColor"] = "#888888";
        theme.Resources.Colors["GrayPressColor"] = "#4a4a4a";

        theme.Resources.Colors["UiColor"] = "#2e2e2e";
        theme.Resources.Colors["UiHoverColor"] = "#444444";
        theme.Resources.Colors["UiPressColor"] = "#282828";

        theme.Resources.Colors["ScrollBackgroundColor"] = "#282828";

        theme.Resources.Colors["ShadowColor"] = "#2B000000";
        return theme;
    }

    public static BaseTheme CreateLight()
    {
        var theme = new BaseTheme { Name = "Light", Variant = ThemeVariant.Light };
        theme.SetDefaults();

        theme.Resources.Colors["ForegroundColor"] = "#101010";
        theme.Resources.Colors["DisabledForegroundColor"] = "#7a7a7a";
        theme.Resources.Colors["BorderColor"] = "#b0b0b0";

        theme.Resources.Colors["BackgroundColor"] = "#f0f0f0";
        theme.Resources.Colors["SecondaryBackgroundColor"] = "#f7f7f7";
        theme.Resources.Colors["TertiaryBackgroundColor"] = "#f5f5f5";
        theme.Resources.Colors["BackgroundHoverColor"] = "#e3e3e3";
        theme.Resources.Colors["BackgroundPressColor"] = "#dadada";

        theme.Resources.Colors["GrayColor"] = "#a0a0a0";
        theme.Resources.Colors["GrayHoverColor"] = "#888888";
        theme.Resources.Colors["GrayPressColor"] = "#666666";

        theme.Resources.Colors["UiColor"] = "#e5e5e5";
        theme.Resources.Colors["UiHoverColor"] = "#d9d9d9";
        theme.Resources.Colors["UiPressColor"] = "#cecece";

        theme.Resources.Colors["ScrollBackgroundColor"] = "#e0e0e0";

        theme.Resources.Colors["ShadowColor"] = "#2B000000";
        return theme;
    }

    public static BaseTheme CreateGray()
    {
        var theme = new BaseTheme { Name = "Gray", Variant = ThemeVariant.Dark };
        theme.SetDefaults();

        theme.Resources.Colors["ForegroundColor"] = "#efefef";
        theme.Resources.Colors["DisabledForegroundColor"] = "#8f8f8f";
        theme.Resources.Colors["BorderColor"] = "#bfbfbf";

        theme.Resources.Colors["BackgroundColor"] = "#2a2a2a";
        theme.Resources.Colors["SecondaryBackgroundColor"] = "#323232";
        theme.Resources.Colors["TertiaryBackgroundColor"] = "#2e2e2e";
        theme.Resources.Colors["BackgroundHoverColor"] = "#585858";
        theme.Resources.Colors["BackgroundPressColor"] = "#1e1e1e";

        theme.Resources.Colors["GrayColor"] = "#707070";
        theme.Resources.Colors["GrayHoverColor"] = "#888888";
        theme.Resources.Colors["GrayPressColor"] = "#505050";

        theme.Resources.Colors["UiColor"] = "#404040";
        theme.Resources.Colors["UiHoverColor"] = "#545454";
        theme.Resources.Colors["UiPressColor"] = "#2e2e2e";

        theme.Resources.Colors["ScrollBackgroundColor"] = "#383838";

        theme.Resources.Colors["ShadowColor"] = "#2B000000";
        return theme;
    }

    public static BaseTheme CreateSystem()
    {
        var isDark = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
        var baseTheme = isDark ? CreateDark() : CreateLight();
        baseTheme.Name = "System";
        return baseTheme;
    }
}