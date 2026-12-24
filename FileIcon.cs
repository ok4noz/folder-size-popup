using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FolderSizePopup;

public sealed class FileIcon : FrameworkElement
{
    private const double Unit = 32;
    private const double LabelSize = 28;

    public static readonly DependencyProperty FileNameProperty = DependencyProperty.Register(nameof(FileName), typeof(string), typeof(FileIcon),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsFolderProperty = DependencyProperty.Register(nameof(IsFolder), typeof(bool), typeof(FileIcon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush FolderBack = Gradient(0x46A9EE, 0x2C8FDB);
    private static readonly Brush FolderFront = Gradient(0x86D3FF, 0x3FA6F5);
    private static readonly Brush Paper = Gradient(0xFFFFFF, 0xE6E6EC);
    private static readonly Brush Fold = Solid(0xC3C3CE);
    private static readonly Brush Zipper = Solid(0x8A8A96);
    private static readonly Typeface LabelFace = new(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly (Brush Color, string[] Types)[] Kinds =
    [
        (Solid(0xD92D20), ["pdf"]),
        (Solid(0x1F66D1), ["doc", "docx", "rtf", "odt"]),
        (Solid(0x1B8A47), ["xls", "xlsx", "csv", "ods"]),
        (Solid(0xD2571B), ["ppt", "pptx", "key"]),
        (Solid(0x0F8F8C), ["png", "jpg", "jpeg", "gif", "bmp", "svg", "webp", "ico", "heic", "psd"]),
        (Solid(0xC22E84), ["mp3", "wav", "m4a", "flac", "mp4", "mov", "mkv", "avi", "webm"]),
        (Solid(0x7B3FC4), ["cs", "js", "ts", "sql", "json", "xml", "html", "css", "py", "ps1", "sh", "bat", "cshtml", "xaml", "csproj", "sln", "config", "yaml", "yml", "md"]),
        (Solid(0x8A5A12), ["zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "cab", "iso", "jar", "nupkg"])
    ];

    private static readonly Brush OtherKind = Solid(0x6B6B76);

    public string FileName
    {
        get => (string)GetValue(FileNameProperty);
        set => SetValue(FileNameProperty, value);
    }

    public bool IsFolder
    {
        get => (bool)GetValue(IsFolderProperty);
        set => SetValue(IsFolderProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        context.PushTransform(new ScaleTransform(size / Unit, size / Unit));
        if (IsFolder) DrawFolder(context);
        else DrawPage(context, size >= LabelSize);
        context.Pop();
    }

    private static void DrawFolder(DrawingContext context)
    {
        context.DrawRoundedRectangle(FolderBack, null, new Rect(2, 5, 13, 9), 2.6, 2.6);
        context.DrawRoundedRectangle(FolderBack, null, new Rect(2, 7.5, 28, 18), 3, 3);
        context.DrawRoundedRectangle(FolderFront, null, new Rect(2, 10.5, 28, 17), 3, 3);
    }

    private void DrawPage(DrawingContext context, bool withLabel)
    {
        var type = Path.GetExtension(FileName).TrimStart('.').ToLowerInvariant();
        var color = Kinds.FirstOrDefault(kind => kind.Types.Contains(type)).Color ?? OtherKind;
        context.DrawGeometry(Paper, null, Shape((8, 2), (19, 2), (26, 9), (26, 28), (24, 30), (8, 30), (6, 28), (6, 4)));
        context.DrawGeometry(Fold, null, Shape((19, 2), (26, 9), (20.5, 9), (19, 7.5)));
        if (color == Kinds[^1].Color)
        {
            var teeth = new Pen(Zipper, 1.4);
            for (var y = 3.5; y < 15; y += 2.6)
            {
                context.DrawLine(teeth, new Point(12.4, y), new Point(14.4, y));
                context.DrawLine(teeth, new Point(14.6, y + 1.3), new Point(16.6, y + 1.3));
            }
        }
        if (!withLabel || type.Length is 0 or > 5)
        {
            context.DrawRoundedRectangle(color, null, new Rect(9.5, 18, 13, 7), 1.6, 1.6);
            return;
        }
        var label = new FormattedText(type.ToUpperInvariant(), CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, LabelFace,
            type.Length > 4 ? 5 : type.Length > 3 ? 6 : 7.2, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawText(label, new Point(16 - label.Width / 2, 21.5 - label.Height / 2));
    }

    private static StreamGeometry Shape(params (double X, double Y)[] points)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            path.PolyLineTo(points.Skip(1).Select(point => new Point(point.X, point.Y)).ToList(), true, true);
        }
        return shape;
    }

    private static SolidColorBrush Solid(int color)
    {
        var brush = new SolidColorBrush(Rgb(color));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Gradient(int top, int bottom)
    {
        var brush = new LinearGradientBrush(Rgb(top), Rgb(bottom), 90);
        brush.Freeze();
        return brush;
    }

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
