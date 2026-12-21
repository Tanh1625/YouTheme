using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassDesk.App.Infrastructure;

/// <summary>
/// Shared color parsing, palette swatches, and custom picker helpers for lyric styling.
/// </summary>
public static class ColorHelper
{
    public static readonly (string Hex, string Name)[] HighlightSwatches =
    [
        ("#FF78D8FF", "Xanh băng"),
        ("#FFFFFFFF", "Trắng sáng"),
        ("#FFFFD666", "Vàng ấm"),
        ("#FFFF8EC7", "Hồng phấn"),
        ("#FF5CE0A0", "Xanh ngọc"),
        ("#FFB48EFF", "Tím dịu"),
        ("#FFFF8A65", "Cam san hô")
    ];

    public static readonly (string Hex, string Name)[] TextSwatches =
    [
        ("#FFEBF0F6", "Trắng dịu"),
        ("#FFFFFFFF", "Trắng tinh"),
        ("#FFC4E8FF", "Xanh nhạt"),
        ("#FFFFF0C2", "Vàng kem"),
        ("#FFFFD6EB", "Hồng nhạt"),
        ("#FFC8D2E0", "Xám bạc")
    ];

    public static Color ParseOrDefault(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        try
        {
            if (ColorConverter.ConvertFromString(hex.Trim()) is Color c)
            {
                return c;
            }
        }
        catch
        {
            // Ignore malformed hex colors.
        }

        return fallback;
    }

    public static SolidColorBrush CreateFrozenBrush(string? hex, Color fallback, byte? overrideAlpha = null)
    {
        var c = ParseOrDefault(hex, fallback);
        if (overrideAlpha.HasValue)
        {
            c = Color.FromArgb(overrideAlpha.Value, c.R, c.G, c.B);
        }

        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string? ShowCustomColorDialog(string? initialHex, Color fallback)
    {
        var initial = ParseOrDefault(initialHex, fallback);
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(initial.R, initial.G, initial.B)
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return null;
        }

        var picked = dialog.Color;
        return ToHex(Color.FromArgb(0xFF, picked.R, picked.G, picked.B));
    }

    public static void PopulateSwatches(
        Panel panel,
        IReadOnlyList<(string Hex, string Name)> swatches,
        string activeHex,
        Action<string> onPick,
        Action? onPickCustom = null,
        Style? swatchStyle = null)
    {
        panel.Children.Clear();

        foreach (var (hex, name) in swatches)
        {
            bool selected = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Background = CreateFrozenBrush(hex, Colors.White),
                ToolTip = $"{name} ({hex})",
                Tag = hex,
                BorderBrush = selected
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                BorderThickness = selected ? new Thickness(2.2) : new Thickness(1)
            };

            if (swatchStyle is not null)
            {
                btn.Style = swatchStyle;
            }

            btn.Click += (_, e) =>
            {
                e.Handled = true;
                onPick(hex);
            };
            panel.Children.Add(btn);
        }

        if (onPickCustom is not null)
        {
            bool isCustom = !swatches.Any(s => string.Equals(s.Hex, activeHex, StringComparison.OrdinalIgnoreCase));
            var customBtn = new Button
            {
                Width = 22,
                Height = 18,
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Content = "•••",
                FontSize = 9,
                Foreground = Brushes.White,
                Background = isCustom ? CreateFrozenBrush(activeHex, Colors.White) : new SolidColorBrush(Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF)),
                BorderBrush = isCustom ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
                BorderThickness = isCustom ? new Thickness(2) : new Thickness(1),
                ToolTip = "Chọn màu bất kỳ..."
            };

            if (Application.Current.TryFindResource("GlassIconButtonStyle") is Style iconStyle)
            {
                customBtn.Style = iconStyle;
            }

            customBtn.Click += (_, e) =>
            {
                e.Handled = true;
                onPickCustom();
            };
            panel.Children.Add(customBtn);
        }
    }
}
