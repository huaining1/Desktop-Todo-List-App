using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

public class GenIcon
{
    public static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "sticky.ico";
        int size = 64;
        using (var bmp = new Bitmap(size, size))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Sticky note body
            var rect = new Rectangle(6, 6, 52, 52);
            using (var path = RoundedRect(rect, 10))
            using (var bg = new SolidBrush(Color.FromArgb(255, 248, 214)))
            using (var border = new Pen(Color.FromArgb(217, 155, 38), 3f))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            // Header stripe
            using (var headerBrush = new SolidBrush(Color.FromArgb(247, 234, 172)))
            {
                g.FillRectangle(headerBrush, 8, 8, 48, 12);
            }

            // Checkmark + lines
            using (var checkPen = new Pen(Color.FromArgb(217, 155, 38), 3.5f))
            {
                checkPen.StartCap = LineCap.Round;
                checkPen.EndCap = LineCap.Round;
                g.DrawLine(checkPen, 16, 33, 21, 38);
                g.DrawLine(checkPen, 21, 38, 29, 28);
                g.DrawLine(checkPen, 34, 33, 47, 33);
                g.DrawLine(checkPen, 16, 46, 47, 46);
            }

            WriteIco(bmp, outPath);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void WriteIco(Bitmap bmp, string outPath)
    {
        using (var ms = new MemoryStream())
        {
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            byte[] pngBytes = ms.ToArray();

            using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                // ICONDIR
                bw.Write((short)0); // Reserved
                bw.Write((short)1); // Type: ICO
                bw.Write((short)1); // Image count

                // ICONDIRENTRY
                bw.Write((byte)bmp.Width);
                bw.Write((byte)bmp.Height);
                bw.Write((byte)0); // Color count
                bw.Write((byte)0); // Reserved
                bw.Write((short)1); // Planes
                bw.Write((short)32); // Bit count
                bw.Write(pngBytes.Length);
                bw.Write(22); // Offset (6 + 16)

                bw.Write(pngBytes);
            }
        }
    }
}
