using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Switcher
{
    /// <summary>Draws the taskbar icon: one account, two that disagree, or none.</summary>
    internal static class TrayIcon
    {
        public static Bitmap Draw(int size, Badge? active, bool mismatch, string? otherColor, bool lightTaskbar)
        {
            var bitmap = new Bitmap(size, size);
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (active == null)
            {
                var width = Math.Max(1.5f, size / 12f);
                using var pen = new Pen(ColorTranslator.FromHtml(lightTaskbar ? "#1A1A1A" : "#FFFFFF"), width) { DashPattern = new[] { 2f, 1.2f } };
                using var outline = Rounded(width / 2, size - width, size * .25f);
                g.DrawPath(pen, outline);
                return bitmap;
            }
            using var shape = Rounded(0, size, size * .25f);
            using var fill = new SolidBrush(ColorTranslator.FromHtml(active.Color));
            g.FillPath(fill, shape);
            if (mismatch)
            {
                var second = otherColor ?? Badges.Colors.First(color => color != active.Color);
                using var half = new SolidBrush(ColorTranslator.FromHtml(second));
                using var corner = new GraphicsPath();
                corner.AddPolygon(new[] { new PointF(size, 0), new PointF(size, size), new PointF(0, size) });
                using var area = new Region(corner);
                g.SetClip(area, CombineMode.Replace);
                g.FillPath(half, shape);
                g.ResetClip();
            }
            if (active.Picture != null && !mismatch)
            {
                DrawPicture(g, active.Picture, size);
            }
            else
            {
                DrawLetter(g, mismatch ? "!" : active.Letter, size);
            }
            return bitmap;
        }

        // Leaves a ring of the account's color around the picture.
        private static void DrawPicture(Graphics g, byte[] png, int size)
        {
            using var stream = new MemoryStream(png);
            using var picture = Image.FromStream(stream);
            using var scaled = new Bitmap(size, size);
            var ring = Math.Max(1.5f, size / 12f);
            using (var small = Graphics.FromImage(scaled))
            {
                small.InterpolationMode = InterpolationMode.HighQualityBicubic;
                small.PixelOffsetMode = PixelOffsetMode.HighQuality;
                small.DrawImage(picture, new RectangleF(ring, ring, size - ring * 2, size - ring * 2));
            }
            using var brush = new TextureBrush(scaled);
            using var shape = Rounded(ring, size - ring * 2, size * .25f - ring / 2);
            g.FillPath(brush, shape);
        }

        private static void DrawLetter(Graphics g, string letter, int size)
        {
            using var path = new GraphicsPath();
            using var family = new FontFamily("Segoe UI");
            path.AddString(letter, family, (int)FontStyle.Bold, size * .8f, PointF.Empty, StringFormat.GenericTypographic);
            var bounds = path.GetBounds();
            using var center = new Matrix();
            center.Translate(size / 2f - bounds.X - bounds.Width / 2, size / 2f - bounds.Y - bounds.Height / 2);
            path.Transform(center);
            using var ink = new SolidBrush(ColorTranslator.FromHtml(Badges.Ink));
            g.FillPath(ink, path);
        }

        private static GraphicsPath Rounded(float start, float size, float radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2;
            path.AddArc(start, start, d, d, 180, 90);
            path.AddArc(start + size - d, start, d, d, 270, 90);
            path.AddArc(start + size - d, start + size - d, d, d, 0, 90);
            path.AddArc(start, start + size - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Icon ToIcon(Bitmap bitmap)
        {
            var handle = bitmap.GetHicon();
            try
            {
                using var borrowed = Icon.FromHandle(handle);
                return (Icon)borrowed.Clone();
            }
            finally
            {
                DestroyIcon(handle);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}
