using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LiminalityV2.Desktop.Models;

public enum BackgroundFitMode
{
    None,
    Fill,
    Uniform,
    UniformToFill
}

public enum BubbleAlignment
{
    Left,
    Right
}

public sealed partial class BackgroundSettings : ObservableObject
{
    [ObservableProperty] private string _imagePath = "";
    [ObservableProperty] private BackgroundFitMode _fitMode = BackgroundFitMode.UniformToFill;
    [ObservableProperty] private double _opacity = 1.0;
    [ObservableProperty] private double _blurRadius = 0.0;
    [ObservableProperty] private string _scrimColor = "#100719";
    [ObservableProperty] private double _scrimOpacity = 0.15;
    [ObservableProperty] private double _leftPanelOpacity = 1.00;
    [ObservableProperty] private double _rightPanelOpacity = 1.00;
    [ObservableProperty] private string _leftPanelColor = "#00000000";
    [ObservableProperty] private string _rightPanelColor = "#00000000";
    [ObservableProperty] private string _searchPanelColor = "#00000000";
    [ObservableProperty] private double _leftPanelBlurRadius = 6.0;
    [ObservableProperty] private double _rightPanelBlurRadius = 6.0;
    [ObservableProperty] private double _searchPanelBlurRadius = 6.0;
}

public sealed partial class GlowSettings : ObservableObject
{
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private string _color = "#4CC2FF";
    [ObservableProperty] private double _blurRadius = 10.0;
    [ObservableProperty] private double _opacity = 0.85;
}

public sealed partial class DropShadowSettings : ObservableObject
{
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private string _color = "#000000";
    [ObservableProperty] private double _blurRadius = 4.0;
    [ObservableProperty] private double _offsetX = 1.0;
    [ObservableProperty] private double _offsetY = 1.0;
    [ObservableProperty] private double _opacity = 0.7;
}

public sealed partial class TextStyleSettings : ObservableObject
{
    // Empty string means "follow system theme foreground".
    [ObservableProperty] private string _color = "";
    [ObservableProperty] private string _fontFamily = "Inter";
    [ObservableProperty] private double _fontSize = 14.0;
    [ObservableProperty] private string _fontWeight = "Normal";
    [ObservableProperty] private GlowSettings _glow = new();
    [ObservableProperty] private DropShadowSettings _dropShadow = new();

    public void Normalize()
    {
        Color ??= "";
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Inter" : FontFamily;
        FontSize = Math.Clamp(FontSize, 8.0, 48.0);
        FontWeight = string.IsNullOrWhiteSpace(FontWeight) ? "Normal" : FontWeight;
        Glow ??= new GlowSettings();
        DropShadow ??= new DropShadowSettings();
    }
}

public sealed partial class BubbleStyleSettings : ObservableObject
{
    [ObservableProperty] private BubbleAlignment _alignment = BubbleAlignment.Right;
    [ObservableProperty] private string _backgroundColor = "#33808080";
    [ObservableProperty] private double _opacity = 1.0;
    [ObservableProperty] private double _cornerRadius = 8.0;
    [ObservableProperty] private string _borderColor = "#00000000";
    [ObservableProperty] private double _borderThickness = 0.0;
    [ObservableProperty] private bool _shadowEnabled;
    [ObservableProperty] private string _shadowColor = "#000000";
    [ObservableProperty] private double _shadowBlur = 12.0;
    [ObservableProperty] private double _shadowSpread = 0.0;
    [ObservableProperty] private double _shadowOffsetX = 0.0;
    [ObservableProperty] private double _shadowOffsetY = 2.0;
    [ObservableProperty] private double _shadowOpacity = 0.35;
    [ObservableProperty] private double _backdropBlurRadius;

    public void Normalize()
    {
        BackgroundColor ??= "#33808080";
        Opacity = Math.Clamp(Opacity, 0.0, 1.0);
        CornerRadius = Math.Clamp(CornerRadius, 0.0, 32.0);
        BorderColor ??= "#00000000";
        BorderThickness = Math.Clamp(BorderThickness, 0.0, 8.0);
        ShadowColor ??= "#000000";
        ShadowBlur = Math.Clamp(ShadowBlur, 0.0, 40.0);
        ShadowSpread = Math.Clamp(ShadowSpread, -10.0, 20.0);
        ShadowOpacity = Math.Clamp(ShadowOpacity, 0.0, 1.0);
        BackdropBlurRadius = Math.Clamp(BackdropBlurRadius, 0.0, 30.0);
    }
}

public sealed partial class LayoutSettings : ObservableObject
{
    [ObservableProperty] private bool _showUsernames = true;
    [ObservableProperty] private bool _showTimestamps = true;
    [ObservableProperty] private string _timestampFormat = "dd MMM HH:mm";
    [ObservableProperty] private bool _compactSpacing;
}

public sealed partial class ThemeSettings : ObservableObject
{
    [ObservableProperty] private int _schemaVersion = 1;
    [ObservableProperty] private string _name = "Default";
    [ObservableProperty] private string _appFontFamily = "Inter";
    [ObservableProperty] private string _userNameColor = "#F5D9FF";
    [ObservableProperty] private string _contactNameColor = "#F5D9FF";
    [ObservableProperty] private string _otherTextColor = "#E6F5F5F7";
    [ObservableProperty] private double _textSizeAdjustment;
    [ObservableProperty] private BackgroundSettings _background = new();
    [ObservableProperty] private TextStyleSettings _senderUsername = new() { FontSize = 12.0, FontWeight = "SemiBold" };
    [ObservableProperty] private TextStyleSettings _receiverUsername = new() { FontSize = 12.0, FontWeight = "SemiBold" };
    [ObservableProperty] private TextStyleSettings _senderMessage = new() { FontSize = 14.0, FontWeight = "Normal" };
    [ObservableProperty] private TextStyleSettings _receiverMessage = new() { FontSize = 14.0, FontWeight = "Normal" };
    [ObservableProperty] private BubbleStyleSettings _senderBubble = new()
    {
        Alignment = BubbleAlignment.Right,
        BackgroundColor = "#160D24",
        Opacity = 0.75,
        CornerRadius = 6,
        BorderColor = "#D946EF",
        BorderThickness = 1,
        BackdropBlurRadius = 6
    };

    [ObservableProperty] private BubbleStyleSettings _receiverBubble = new()
    {
        Alignment = BubbleAlignment.Left,
        BackgroundColor = "#160D24",
        Opacity = 0.75,
        CornerRadius = 6,
        BorderColor = "#D946EF",
        BorderThickness = 1,
        BackdropBlurRadius = 6
    };
    
    [ObservableProperty] private LayoutSettings _layout = new();

    public static ThemeSettings CreateDefault() => new();

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name;
        AppFontFamily = string.IsNullOrWhiteSpace(AppFontFamily) ? "Inter" : AppFontFamily.Trim();
        TextSizeAdjustment = Math.Clamp(TextSizeAdjustment, -4.0, 8.0);
        Background ??= new BackgroundSettings();
        Background.ImagePath ??= "";
        Background.Opacity = Math.Clamp(Background.Opacity, 0.0, 1.0);
        Background.BlurRadius = Math.Clamp(Background.BlurRadius, 0.0, 60.0);
        Background.ScrimOpacity = Math.Clamp(Background.ScrimOpacity, 0.0, 1.0);
        Background.LeftPanelOpacity = Math.Clamp(Background.LeftPanelOpacity, 0.0, 1.0);
        Background.RightPanelOpacity = Math.Clamp(Background.RightPanelOpacity, 0.0, 1.0);
        Background.LeftPanelBlurRadius = Math.Clamp(Background.LeftPanelBlurRadius, 0.0, 30.0);
        Background.RightPanelBlurRadius = Math.Clamp(Background.RightPanelBlurRadius, 0.0, 30.0);
        Background.SearchPanelBlurRadius = Math.Clamp(Background.SearchPanelBlurRadius, 0.0, 30.0);

        SenderUsername ??= new TextStyleSettings { FontSize = 12.0, FontWeight = "SemiBold" };
        ReceiverUsername ??= new TextStyleSettings { FontSize = 12.0, FontWeight = "SemiBold" };
        SenderMessage ??= new TextStyleSettings { FontSize = 14.0, FontWeight = "Normal" };
        ReceiverMessage ??= new TextStyleSettings { FontSize = 14.0, FontWeight = "Normal" };
        SenderUsername.Normalize();
        ReceiverUsername.Normalize();
        SenderMessage.Normalize();
        ReceiverMessage.Normalize();

        SenderBubble ??= new BubbleStyleSettings { Alignment = BubbleAlignment.Right };
        ReceiverBubble ??= new BubbleStyleSettings { Alignment = BubbleAlignment.Left };
        SenderBubble.Normalize();
        ReceiverBubble.Normalize();
        Layout ??= new LayoutSettings();
        Layout.TimestampFormat = string.IsNullOrWhiteSpace(Layout.TimestampFormat) ? "dd MMM HH:mm" : Layout.TimestampFormat;
        
        UserNameColor = string.IsNullOrWhiteSpace(UserNameColor) ? "#FFFFFFFF" : UserNameColor.Trim();
        ContactNameColor = string.IsNullOrWhiteSpace(ContactNameColor) ? "#FFFFFFFF" : ContactNameColor.Trim();
        OtherTextColor = string.IsNullOrWhiteSpace(OtherTextColor) ? "#FFFFFFFF" : OtherTextColor.Trim();
    }
}