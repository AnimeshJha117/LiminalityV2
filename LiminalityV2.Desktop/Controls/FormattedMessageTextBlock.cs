using System;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace LiminalityV2.Desktop.Controls;

public sealed class FormattedMessageTextBlock : TextBlock
{
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<FormattedMessageTextBlock, string?>(nameof(Message));
    
    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == MessageProperty)
            RebuildInlines();
    }

    private void RebuildInlines()
    {
        Inlines?.Clear();

        var message = Message ?? "";
        if (message.Length == 0)
        {
            Text = "";
            return;
        }

        // Leave ordinary messages on TextBlock's plain-text path.
        if (!ContainsMarker(message))
        {
            Text = message;
            return;
        }

        Text = null;
        var index = 0;
        AppendFormatted(Inlines, message, ref index, closingMarker: null);
    }

    private static bool ContainsMarker(string text) => text.IndexOfAny(['*', '~', '_', '`', '|', '[']) >= 0;

    private static void AppendFormatted(InlineCollection target, string text, ref int index, string? closingMarker)
    {
        var plain = new StringBuilder();

        void FlushPlain()
        {
            if (plain.Length == 0)
                return;

            target.Add(new Run { Text = plain.ToString() });
            plain.Clear();
        }

        while (index < text.Length)
        {
            if (closingMarker is not null &&
                StartsAt(text, index, closingMarker))
            {
                FlushPlain();
                index += closingMarker.Length;
                return;
            }

            // Backslash escapes a formatting character, e.g. \* displays *.
            if (text[index] == '\\' && index + 1 < text.Length && IsMarkerCharacter(text[index + 1]))
            {
                plain.Append(text[index + 1]);
                index += 2;
                continue;
            }
            
            if (TryReadMarkdownLink(text, index, out var label, out var uri, out var consumed))
            {
                FlushPlain();

                var linkText = new TextBlock
                {
                    Text = label,
                    TextDecorations = Avalonia.Media.TextDecorations.Underline
                };

                target.Add(new InlineUIContainer(new HyperlinkButton
                {
                    Content = linkText,
                    NavigateUri = uri,
                    Padding = new Thickness(0),
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush(Color.Parse("#79B8FF"))
                }));

                index += consumed;
                continue;
            }

            if (TryGetMarker(text, index, out var marker, out var format))
            {
                var closeAt = FindClosingMarker(text, index + marker.Length, marker);
                if (closeAt < 0)
                {
                    // Unmatched markers stay visible as literal text.
                    plain.Append(marker);
                    index += marker.Length;
                    continue;
                }

                FlushPlain();
                index += marker.Length;
                
                if (format == Format.Spoiler)
                {
                    var hiddenText = text.Substring(index, closeAt - index);
                    target.Add(new InlineUIContainer(new SpoilerButton(hiddenText)));
                    index = closeAt + marker.Length;
                    continue;
                }

                var span = new Span();

                switch (format)
                {
                    case Format.Bold:
                        span.FontWeight = Avalonia.Media.FontWeight.Bold;
                        break;

                    case Format.Italic:
                        span.FontStyle = Avalonia.Media.FontStyle.Italic;
                        break;

                    case Format.Strikethrough:
                        span.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
                        break;

                    case Format.Underline:
                        span.TextDecorations = Avalonia.Media.TextDecorations.Underline;
                        break;

                    case Format.Code:
                        span.FontFamily = new FontFamily("Consolas");
                        break;
                }

                if (format == Format.Code)
                {
                    span.Inlines.Add(new Run
                    {
                        Text = text.Substring(index, closeAt - index)
                    });
                    index = closeAt + marker.Length;
                }
                else
                {
                    AppendFormatted(span.Inlines, text, ref index, marker);
                }

                target.Add(span);
                continue;
            }

            plain.Append(text[index]);
            index++;
        }

        FlushPlain();
    }

    private static bool TryGetMarker(string text, int index, out string marker, out Format format)
    {
        if (StartsAt(text, index, "||"))
        {
            marker = "||";
            format = Format.Spoiler;
            return true;
        }
        
        if (StartsAt(text, index, "**"))
        {
            marker = "**";
            format = Format.Bold;
            return true;
        }

        if (StartsAt(text, index, "~~"))
        {
            marker = "~~";
            format = Format.Strikethrough;
            return true;
        }

        if (StartsAt(text, index, "__"))
        {
            marker = "__";
            format = Format.Underline;
            return true;
        }

        if (StartsAt(text, index, "`"))
        {
            marker = "`";
            format = Format.Code;
            return true;
        }

        if (StartsAt(text, index, "*") || StartsAt(text, index, "_"))
        {
            marker = text[index].ToString();
            format = Format.Italic;
            return true;
        }

        marker = "";
        format = default;
        return false;
    }

    private static int FindClosingMarker(string text, int start, string marker)
    {
        for (var i = start; i <= text.Length - marker.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (StartsAt(text, i, marker))
                return i;
        }

        return -1;
    }

    private static bool StartsAt(string text, int index, string value) => index + value.Length <= text.Length &&
                                                                          string.Compare(text, index, value, 0, value.Length, StringComparison.Ordinal) == 0;

    private static bool IsMarkerCharacter(char value) => value is '*' or '~' or '_' or '`';
    
    private static bool TryReadMarkdownLink(string text, int start, out string label, out Uri? uri, out int consumed)
    {
        label = "";
        uri = null;
        consumed = 0;

        if (start >= text.Length || text[start] != '[')
            return false;

        var labelEnd = text.IndexOf(']', start + 1);
        if (labelEnd <= start + 1 || labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(')
            return false;

        var urlEnd = text.IndexOf(')', labelEnd + 2);
        if (urlEnd < 0)
            return false;

        var target = text.Substring(labelEnd + 2, urlEnd - labelEnd - 2).Trim();

        if (!Uri.TryCreate(target, UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
            return false;

        label = text.Substring(start + 1, labelEnd - start - 1);
        uri = parsedUri;
        consumed = urlEnd - start + 1;
        return true;
    }

    private sealed class SpoilerButton : Button
    {
        private readonly TextBlock _spoilerText;
        private bool _revealed;

        public SpoilerButton(string text)
        {
            _spoilerText = new TextBlock
            {
                Text = text,
                Foreground = Brushes.DimGray,
                TextWrapping = TextWrapping.NoWrap
            };

            Content = _spoilerText;
            Padding = new Thickness(3, 0);
            Background = Brushes.DimGray;
            BorderThickness = new Thickness(0);
            Click += Reveal;
        }

        private void Reveal(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_revealed)
                return;

            _revealed = true;
            _spoilerText.ClearValue(TextBlock.ForegroundProperty);
            Background = Brushes.Transparent;
            Padding = new Thickness(0);
        }
    }

    private enum Format
    {
        Bold,
        Italic,
        Strikethrough,
        Underline,
        Code,
        Spoiler
    }
}