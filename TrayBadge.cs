using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;

namespace GlobalReminder
{
    internal struct TrayBadgeCounts
    {
        internal readonly int Within24Hours;
        internal readonly int Within3Days;
        internal readonly int Within7Days;

        private TrayBadgeCounts(int within24Hours, int within3Days, int within7Days)
        {
            Within24Hours = within24Hours;
            Within3Days = within3Days;
            Within7Days = within7Days;
        }

        internal static TrayBadgeCounts FromReminders(IEnumerable<Reminder> reminders, DateTime nowUtc)
        {
            DateTime limit24Hours = nowUtc.AddHours(24);
            DateTime limit3Days = nowUtc.AddDays(3);
            DateTime limit7Days = nowUtc.AddDays(7);
            int within24Hours = 0, within3Days = 0, within7Days = 0;
            foreach (var reminder in reminders)
            {
                DateTime dueUtc = reminder.DueUtc;
                if (reminder.Status != "待发送" || dueUtc < nowUtc || dueUtc > limit7Days) continue;

                within7Days++;
                if (dueUtc <= limit3Days) within3Days++;
                if (dueUtc <= limit24Hours) within24Hours++;
            }
            return new TrayBadgeCounts(within24Hours, within3Days, within7Days);
        }

        internal TrayBadgeCounts ForIcon()
        {
            // Every count above 99 renders as the same label.
            return new TrayBadgeCounts(Math.Min(Within24Hours, 100), Math.Min(Within3Days, 100), Math.Min(Within7Days, 100));
        }
    }

    internal static class TrayBadge
    {
        // Draw at 4x the standard 16 px tray size so Windows can scale the edges cleanly.
        private const int Size = 64;

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        internal static Icon Create(Icon original, TrayBadgeCounts counts)
        {
            using (var bitmap = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            {
                using (var image = original.ToBitmap())
                using (var graphics = Graphics.FromImage(bitmap))
                using (var outline = new Pen(Color.White, 1.5f))
                using (var fill = new SolidBrush(Color.FromArgb(24, 88, 183)))
                using (var format = new StringFormat(StringFormat.GenericTypographic))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(image, new Rectangle(0, 0, Size, Size));
                    format.FormatFlags |= StringFormatFlags.NoWrap;
                    DrawCount(graphics, outline, fill, format, counts.Within24Hours, false, false);
                    DrawCount(graphics, outline, fill, format, counts.Within3Days, true, false);
                    DrawCount(graphics, outline, fill, format, counts.Within7Days, true, true);
                }

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        private static void DrawCount(Graphics graphics, Pen outline, Brush fill, StringFormat format,
            int count, bool right, bool bottom)
        {
            if (count == 0) return;

            const float inset = 2;
            const float diameter = 28;
            string label = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
            float fontSize = label.Length == 1 ? 22 : label.Length == 2 ? 20 : 13;
            var bounds = new RectangleF(right ? Size - diameter - inset : inset,
                bottom ? Size - diameter - inset : inset, diameter, diameter);

            using (var family = new FontFamily("Segoe UI"))
            using (var glyphs = new GraphicsPath())
            using (var placement = new Matrix())
            {
                graphics.FillEllipse(fill, bounds);
                graphics.DrawEllipse(outline, bounds);
                glyphs.AddString(label, family, (int)FontStyle.Bold, fontSize, PointF.Empty, format);
                // Center the visible digit outlines independently of the font's line spacing.
                var glyphBounds = glyphs.GetBounds();
                placement.Translate(bounds.Left + (diameter - glyphBounds.Width) / 2 - glyphBounds.Left,
                    bounds.Top + (diameter - glyphBounds.Height) / 2 - glyphBounds.Top);
                glyphs.Transform(placement);
                graphics.FillPath(Brushes.White, glyphs);
            }
        }
    }
}
