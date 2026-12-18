using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Run in the source directory. No image files or fonts are needed.
static class MakeIcon
{
    static void Cap(Graphics g, Color color, float inset, float top, float bottom, float r)
    {
        float d = r * 2, right = 64 - inset - d;
        using (var p = new GraphicsPath())
        using (var b = new SolidBrush(color))
        {
            p.AddArc(inset, top, d, d, 180, 90);
            p.AddArc(right, top, d, d, 270, 90);
            p.AddArc(right, bottom - d, d, d, 0, 90);
            p.AddArc(inset, bottom - d, d, d, 90, 90);
            p.CloseFigure();
            g.FillPath(b, p);
        }
    }

    static Bitmap Draw(int size)
    {
        var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        Color ink = Color.FromArgb(34, 43, 64);
        using (var g = Graphics.FromImage(image))
        using (var brush = new SolidBrush(ink))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(size / 64f, size / 64f);
            float edge = size < 24 ? 3f : 2f;
            Cap(g, ink, 1, 1, 63, 14);
            Cap(g, Color.FromArgb(231, 141, 27), 1 + edge, 1 + edge, 63 - edge, 14 - edge);
            if (size >= 32)
                Cap(g, Color.FromArgb(255, 232, 161), 3, 3, 52, 12);
            Cap(g, Color.FromArgb(255, 202, 88), 1 + edge, size >= 32 ? 5 : 1 + edge, 54, 14 - edge);
            for (int i = 0; i < 4; i++)
            {
                var s = g.Save();
                bool outer = i == 0 || i == 3;
                int sign = i < 2 ? -1 : 1;
                g.TranslateTransform(32 + sign * (outer ? 17 : 6), outer ? 24 : 17);
                g.RotateTransform(sign * (outer ? 25 : 10));
                float height = outer ? 6.4f : 7.1f;
                g.FillEllipse(brush, -4.7f, -height, 9.4f, 2 * height);
                g.Restore(s);
            }
            using (var p = new GraphicsPath())
            {
                p.AddBezier(32, 27, 38, 27, 40, 32, 45, 37);
                p.AddBezier(45, 37, 51, 44, 44, 50, 37, 47);
                p.AddBezier(37, 47, 33, 45.5f, 31, 45.5f, 27, 47);
                p.AddBezier(27, 47, 20, 50, 13, 44, 19, 37);
                p.AddBezier(19, 37, 24, 32, 26, 27, 32, 27);
                g.FillPath(brush, p);
            }
        }
        return image;
    }

    static void Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        int start = 6 + 16 * sizes.Length;
        using (var w = new BinaryWriter(File.Create("paw.ico")))
        using (var data = new MemoryStream())
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)sizes.Length);
            foreach (int size in sizes)
            using (var image = Draw(size))
            {
                if (size == 256 && Array.IndexOf(args, "--preview") != -1)
                    image.Save("preview.png", ImageFormat.Png);
                int offset = (int)data.Length;
                image.Save(data, ImageFormat.Png);
                w.Write((byte)(size % 256));
                w.Write((byte)(size % 256));
                w.Write((ushort)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write((int)data.Length - offset);
                w.Write(start + offset);
            }
            w.Write(data.ToArray());
        }
    }
}
