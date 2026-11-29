using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LogoExport;

/// <summary>
/// Logo de BL4 Trainer : badge hexagonal sombre bordé d'un dégradé jaune-orange,
/// éclair stylisé, réticule et bande de rayures « danger ». Un seul dessin, exporté en
/// SVG, PNG, ICO (multi-tailles), images de l'installateur et bannière du README.
/// </summary>
static class Program
{
    const double S = 512;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static readonly Point[] Bolt = [new(300, 86), new(166, 292), new(250, 292), new(206, 438), new(352, 220), new(268, 220)];
    static readonly Point Center = new(256, 262);

    [STAThread]
    static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        string assets = Path.Combine(root, "src", "BL4Trainer.App", "Assets");
        string docs = Path.Combine(root, "docs");
        string installer = Path.Combine(root, "installer");
        foreach (var d in new[] { assets, docs, installer }) Directory.CreateDirectory(d);

        File.WriteAllText(Path.Combine(docs, "logo.svg"), Svg(), new UTF8Encoding(false));
        SavePng(Render(512, dc => DrawLogo(dc, 512)), Path.Combine(docs, "logo-512.png"));
        SavePng(Render(256, dc => DrawLogo(dc, 256)), Path.Combine(assets, "logo-256.png"));
        SavePng(Render(1280, 400, DrawBanner), Path.Combine(docs, "banner.png"));
        WriteIco(Path.Combine(assets, "BL4Trainer.ico"), [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]);

        // Images de l'assistant d'installation (Inno Setup, style moderne) en 100 % et 200 %.
        SaveBmp(Render(164, 314, dc => DrawWizardSide(dc, 164, 314)), Path.Combine(installer, "wizard-164.bmp"));
        SaveBmp(Render(328, 628, dc => DrawWizardSide(dc, 328, 628)), Path.Combine(installer, "wizard-328.bmp"));
        SaveBmp(Render(55, 55, dc => DrawWizardSmall(dc, 55)), Path.Combine(installer, "wizard-small-55.bmp"));
        SaveBmp(Render(110, 110, dc => DrawWizardSmall(dc, 110)), Path.Combine(installer, "wizard-small-110.bmp"));

        Console.WriteLine($"Logo exporté dans {assets}, {docs} et {installer}");
        return 0;
    }

    // ---------------------------------------------------------------- dessin

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush Fill(string hex, double opacity = 1) => new(C(hex)) { Opacity = opacity };

    static Point[] Hex(double r) => Enumerable.Range(0, 6)
        .Select(i => { double a = Math.PI / 180 * (-90 + 60 * i); return new Point(256 + r * Math.Cos(a), 256 + r * Math.Sin(a)); })
        .ToArray();

    static PathGeometry Polygon(IEnumerable<Point> pts)
    {
        var list = pts.ToList();
        var fig = new PathFigure { StartPoint = list[0], IsClosed = true, IsFilled = true };
        foreach (var p in list.Skip(1)) fig.Segments.Add(new LineSegment(p, true));
        return new PathGeometry([fig]);
    }

    static Geometry Shift(Geometry g, double dx, double dy)
    {
        var c = g.Clone();
        c.Transform = new TranslateTransform(dx, dy);
        return c;
    }

    static IEnumerable<Point[]> Stripes(double top, double bottom)
    {
        double h = bottom - top;
        for (double x = -120; x < 640; x += 56)
            yield return [new(x, bottom), new(x + 28, bottom), new(x + 28 + h, top), new(x + h, top)];
    }

    /// <summary>Logo dans un carré de <paramref name="size"/> px (version simplifiée sous 40 px).</summary>
    static void DrawLogo(DrawingContext dc, double size)
    {
        bool small = size < 40;
        dc.PushTransform(new ScaleTransform(size / S, size / S));
        var hex = Polygon(Hex(small ? 232 : 226));

        if (!small) dc.DrawGeometry(Fill("#000000", 0.45), null, Shift(hex, 0, 12));
        var bg = new LinearGradientBrush(C("#252C3D"), C("#0A0C11"), 90);
        dc.DrawGeometry(bg, null, hex);

        if (!small)
        {
            // Réticule
            var ring = new Pen(Fill("#FFC62E", 0.22), 10);
            dc.DrawEllipse(null, ring, Center, 146, 146);
            var tick = new Pen(Fill("#FFC62E", 0.34), 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(tick, new Point(Center.X - 176, Center.Y), new Point(Center.X - 118, Center.Y));
            dc.DrawLine(tick, new Point(Center.X + 118, Center.Y), new Point(Center.X + 176, Center.Y));
            dc.DrawLine(tick, new Point(Center.X, Center.Y - 176), new Point(Center.X, Center.Y - 134));

            // Bande de rayures en bas, dans l'hexagone
            dc.PushClip(Polygon(Hex(214)));
            dc.DrawRectangle(Fill("#14161B"), null, new Rect(0, 396, S, 54));
            foreach (var s in Stripes(396, 450)) dc.DrawGeometry(Fill("#FFC62E", 0.9), null, Polygon(s));
            dc.Pop();
        }

        // Éclair : ombre dure, contour sombre, dégradé
        var bolt = Polygon(Bolt);
        if (!small) dc.DrawGeometry(Fill("#000000", 0.55), null, Shift(bolt, 10, 12));
        var boltFill = new LinearGradientBrush(C("#FFE36B"), C("#FF951C"), 90);
        dc.DrawGeometry(boltFill, new Pen(Fill("#0A0C11"), small ? 30 : 14) { LineJoin = PenLineJoin.Round }, bolt);

        // Bordure dégradée par-dessus
        var rim = new LinearGradientBrush(C("#FFD54F"), C("#FF8A1F"), new Point(0, 0), new Point(1, 1));
        dc.DrawGeometry(null, new Pen(rim, small ? 46 : 26) { LineJoin = PenLineJoin.Round }, hex);
        dc.Pop();
    }

    static FormattedText Text(string text, double size, Brush brush, FontWeight weight, FontStretch stretch, string family = "Bahnschrift") =>
        new(text, Inv, FlowDirection.LeftToRight, new Typeface(new FontFamily(family), FontStyles.Normal, weight, stretch), size, brush, 1.0);

    static void DrawBanner(DrawingContext dc)
    {
        const double w = 1280, h = 400;
        dc.DrawRectangle(new LinearGradientBrush(C("#1E190D"), C("#0A0C11"), new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, w, h));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, 12)));
        dc.DrawRectangle(Fill("#14161B"), null, new Rect(0, 0, w, 12));
        for (double x = -20; x < w + 40; x += 28)
            dc.DrawGeometry(Fill("#FFC62E"), null, Polygon([new(x, 12), new(x + 14, 12), new(x + 26, 0), new(x + 12, 0)]));
        dc.Pop();

        dc.PushTransform(new TranslateTransform(70, 62));
        DrawLogo(dc, 290);
        dc.Pop();

        var title = Text("BL4", 132, Fill("#FFC62E"), FontWeights.Bold, FontStretches.Condensed);
        dc.DrawText(title, new Point(410, 78));
        dc.DrawText(Text(" TRAINER", 132, Fill("#EEF0F5"), FontWeights.Bold, FontStretches.Condensed), new Point(410 + title.WidthIncludingTrailingWhitespace, 78));
        dc.DrawText(Text("Éditeur de sauvegarde · Armurerie · Trainer en direct", 34, Fill("#C9CEDA"), FontWeights.Light, FontStretches.Normal), new Point(416, 236));
        dc.DrawText(Text("Pour Borderlands 4 sur Windows · solo", 26, Fill("#8C95AA"), FontWeights.Normal, FontStretches.Normal), new Point(416, 288));
    }

    static void DrawWizardSide(DrawingContext dc, double w, double h)
    {
        double k = w / 164;
        dc.DrawRectangle(new LinearGradientBrush(C("#1E190D"), C("#0A0C11"), 90), null, new Rect(0, 0, w, h));
        dc.PushTransform(new TranslateTransform((w - 120 * k) / 2, 34 * k));
        DrawLogo(dc, 120 * k);
        dc.Pop();
        var t1 = Text("BL4", 30 * k, Fill("#FFC62E"), FontWeights.Bold, FontStretches.Condensed);
        var t2 = Text(" TRAINER", 30 * k, Fill("#EEF0F5"), FontWeights.Bold, FontStretches.Condensed);
        double x = (w - t1.WidthIncludingTrailingWhitespace - t2.Width) / 2;
        dc.DrawText(t1, new Point(x, 168 * k));
        dc.DrawText(t2, new Point(x + t1.WidthIncludingTrailingWhitespace, 168 * k));
        dc.PushClip(new RectangleGeometry(new Rect(0, h - 14 * k, w, 14 * k)));
        dc.DrawRectangle(Fill("#14161B"), null, new Rect(0, h - 14 * k, w, 14 * k));
        for (double sx = -20 * k; sx < w + 40 * k; sx += 24 * k)
            dc.DrawGeometry(Fill("#FFC62E"), null, Polygon([new(sx, h), new(sx + 12 * k, h), new(sx + 26 * k, h - 14 * k), new(sx + 14 * k, h - 14 * k)]));
        dc.Pop();
    }

    static void DrawWizardSmall(DrawingContext dc, double size)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size));
        dc.PushTransform(new TranslateTransform(size * 0.04, size * 0.04));
        DrawLogo(dc, size * 0.92);
        dc.Pop();
    }

    // ---------------------------------------------------------------- export

    static BitmapSource Render(int size, Action<DrawingContext> draw) => Render(size, size, draw);

    static BitmapSource Render(double w, double h, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    static byte[] PngBytes(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    static void SavePng(BitmapSource bmp, string path) => File.WriteAllBytes(path, PngBytes(bmp));

    static void SaveBmp(BitmapSource bmp, string path)
    {
        var enc = new BmpBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bmp, PixelFormats.Bgr24, null, 0)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>ICO multi-tailles à entrées PNG (pris en charge depuis Windows Vista).</summary>
    static void WriteIco(string path, int[] sizes)
    {
        var images = sizes.Select(s => PngBytes(Render(s, dc => DrawLogo(dc, s)))).ToList();
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) w.Write(img);
    }

    static string Pts(IEnumerable<Point> pts) => string.Join(' ', pts.Select(p => $"{p.X.ToString("0.##", Inv)},{p.Y.ToString("0.##", Inv)}"));

    static string Svg()
    {
        var sb = new StringBuilder();
        sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 512 512\" width=\"512\" height=\"512\">");
        sb.AppendLine("  <title>BL4 Trainer</title>");
        sb.AppendLine("  <defs>");
        sb.AppendLine("    <linearGradient id=\"bg\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#252C3D\"/><stop offset=\"1\" stop-color=\"#0A0C11\"/></linearGradient>");
        sb.AppendLine("    <linearGradient id=\"rim\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFD54F\"/><stop offset=\"1\" stop-color=\"#FF8A1F\"/></linearGradient>");
        sb.AppendLine("    <linearGradient id=\"bolt\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFE36B\"/><stop offset=\"1\" stop-color=\"#FF951C\"/></linearGradient>");
        sb.AppendLine($"    <clipPath id=\"inner\"><polygon points=\"{Pts(Hex(214))}\"/></clipPath>");
        sb.AppendLine("  </defs>");
        sb.AppendLine($"  <polygon points=\"{Pts(Hex(226))}\" transform=\"translate(0 12)\" fill=\"#000\" fill-opacity=\".45\"/>");
        sb.AppendLine($"  <polygon points=\"{Pts(Hex(226))}\" fill=\"url(#bg)\"/>");
        sb.AppendLine($"  <circle cx=\"{Center.X}\" cy=\"{Center.Y}\" r=\"146\" fill=\"none\" stroke=\"#FFC62E\" stroke-opacity=\".22\" stroke-width=\"10\"/>");
        sb.AppendLine("  <g stroke=\"#FFC62E\" stroke-opacity=\".34\" stroke-width=\"10\" stroke-linecap=\"round\">");
        sb.AppendLine($"    <line x1=\"{Center.X - 176}\" y1=\"{Center.Y}\" x2=\"{Center.X - 118}\" y2=\"{Center.Y}\"/>");
        sb.AppendLine($"    <line x1=\"{Center.X + 118}\" y1=\"{Center.Y}\" x2=\"{Center.X + 176}\" y2=\"{Center.Y}\"/>");
        sb.AppendLine($"    <line x1=\"{Center.X}\" y1=\"{Center.Y - 176}\" x2=\"{Center.X}\" y2=\"{Center.Y - 134}\"/>");
        sb.AppendLine("  </g>");
        sb.AppendLine("  <g clip-path=\"url(#inner)\">");
        sb.AppendLine("    <rect x=\"0\" y=\"396\" width=\"512\" height=\"54\" fill=\"#14161B\"/>");
        sb.AppendLine("    <g fill=\"#FFC62E\" fill-opacity=\".9\">");
        foreach (var s in Stripes(396, 450)) sb.AppendLine($"      <polygon points=\"{Pts(s)}\"/>");
        sb.AppendLine("    </g>");
        sb.AppendLine("  </g>");
        sb.AppendLine($"  <polygon points=\"{Pts(Bolt)}\" transform=\"translate(10 12)\" fill=\"#000\" fill-opacity=\".55\"/>");
        sb.AppendLine($"  <polygon points=\"{Pts(Bolt)}\" fill=\"url(#bolt)\" stroke=\"#0A0C11\" stroke-width=\"14\" stroke-linejoin=\"round\"/>");
        sb.AppendLine($"  <polygon points=\"{Pts(Hex(226))}\" fill=\"none\" stroke=\"url(#rim)\" stroke-width=\"26\" stroke-linejoin=\"round\"/>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }
}
