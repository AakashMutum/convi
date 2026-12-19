using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShapePath = System.Windows.Shapes.Path;
using Shape = System.Windows.Shapes.Shape;

namespace Convi.App.Views;

/// <summary>
/// The convi mark (a rounded tile with two turning arrows), drawn in the
/// active theme's colours so it changes with the colour scheme and mode.
/// </summary>
public sealed class LogoMark : Viewbox
{
    private const string Tile = "M14,0 H50 A14,14 0 0 1 64,14 V50 A14,14 0 0 1 50,64 H14 A14,14 0 0 1 0,50 V14 A14,14 0 0 1 14,0 Z";
    private const string Arcs = "M17.9,26.9 A15,15 0 0 1 44.3,23.4 M46.1,37.1 A15,15 0 0 1 19.7,40.6";
    private const string Heads = "M48.3,29.1 L49.4,18.6 L38.0,26.6 Z M15.7,34.9 L14.6,45.4 L26.0,37.4 Z";

    public LogoMark()
    {
        Stretch = Stretch.Uniform;
        var canvas = new Canvas { Width = 64, Height = 64 };
        var tile = new ShapePath { Data = Geometry.Parse(Tile) };
        tile.SetResourceReference(Shape.FillProperty, "ButtonFill");
        var arcs = new ShapePath { Data = Geometry.Parse(Arcs), StrokeThickness = 6.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Flat };
        arcs.SetResourceReference(Shape.StrokeProperty, "ButtonText");
        var heads = new ShapePath { Data = Geometry.Parse(Heads), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
        heads.SetResourceReference(Shape.FillProperty, "ButtonText");
        heads.SetResourceReference(Shape.StrokeProperty, "ButtonText");
        canvas.Children.Add(tile);
        canvas.Children.Add(arcs);
        canvas.Children.Add(heads);
        Child = canvas;
    }

    /// <summary>The mark in the given colours, for window and tray icons.</summary>
    public static DrawingImage Drawing(Brush tile, Brush mark)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(tile, null, Geometry.Parse(Tile)));
        var pen = new Pen(mark, 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
        group.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(Arcs)));
        group.Children.Add(new GeometryDrawing(mark, new Pen(mark, 1.5) { LineJoin = PenLineJoin.Round }, Geometry.Parse(Heads)));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>The mark as pixels, for the tray icon.</summary>
    public static BitmapSource Render(Brush tile, Brush mark, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawImage(Drawing(tile, mark), new Rect(0, 0, size, size));
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }
}
