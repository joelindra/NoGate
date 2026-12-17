using System;
using System.Collections.Generic;
using System.Drawing;

namespace NoGate
{
    // Each number is one five-pixel row, most significant pixel on the left.
    internal static class PixelArt
    {
        private static readonly Dictionary<char, int[]> Glyphs = new Dictionary<char, int[]>
        {
            { 'N', new[] {17,25,25,21,19,19,17} }, { 'o', new[] {0,0,14,17,17,17,14} },
            { 'G', new[] {15,16,16,23,17,17,15} }, { 'a', new[] {0,0,14,1,15,17,15} },
            { 't', new[] {8,8,30,8,8,9,6} }, { 'e', new[] {0,0,14,17,31,16,15} },
            { '0', new[] {14,17,19,21,25,17,14} }, { '1', new[] {4,12,4,4,4,4,14} },
            { '2', new[] {30,1,1,14,16,16,31} }, { '3', new[] {30,1,1,14,1,1,30} },
            { '4', new[] {2,6,10,18,31,2,2} }, { '5', new[] {31,16,16,30,1,1,30} },
            { '6', new[] {14,16,16,30,17,17,14} }, { '7', new[] {31,1,2,4,8,8,8} },
            { '8', new[] {14,17,17,14,17,17,14} }, { '9', new[] {14,17,17,15,1,1,14} },
            { '%', new[] {25,25,2,4,8,19,19} }, { '<', new[] {1,2,4,8,4,2,1} }
        };

        public static void Text(Graphics g, string text, Rectangle area, Color color, bool right = false)
        {
            int columns = text.Length * 6 - 1;
            int pixel = Math.Max(1, Math.Min(area.Width / columns, area.Height / 7));
            int x = right ? area.Right - columns * pixel : area.Left;
            int y = area.Top + (area.Height - 7 * pixel) / 2;
            using (var brush = new SolidBrush(color))
                foreach (char c in text)
                {
                    int[] rows;
                    if (Glyphs.TryGetValue(c, out rows))
                        for (int row = 0; row < 7; row++)
                            for (int i = 0; i < 5; i++)
                                if ((rows[row] & (16 >> i)) != 0)
                                    g.FillRectangle(brush, x + i * pixel, y + row * pixel, pixel, pixel);
                    x += 6 * pixel;
                }
        }

        private static readonly string[][] Faces = {
            new[] { ".....#.....", ".....+.....", "..+++++++..", ".#########.", ".#.......#.",
                    "##.##.##.##", "##.##.##.##", ".#.......#.", ".#########.", "...#####..." },
            new[] { ".#.......#.", ".##.....##.", ".#+++++++#.", "###########", "###..#..###",
                    "###..#..###", "###########", ".###...###.", "..#######..", "..##...##.." },
            new[] { "..#.....#..", "...#...#...", "..+++++++..", ".#########.", "##..###..##",
                    "##..###..##", "###########", "#.#######.#", "#.#.....#.#", "...##.##..." },
            new[] { "....+++....", "..++###++..", ".#########.", ".#########.", "##..###..##",
                    "##..###..##", "###########", "###.###.###", "##...#...##", "#.........#" },
            new[] { "...........", "...+++++...", "..+######..", ".#########.", ".#.......#.",
                    "##.##.##.##", "##.##.##.##", "##.......##", ".#########.", "..##...##.." }
        };
        private static readonly Color[] Colors = { Theme.Accent, Theme.Violet, Theme.Warning,
            Color.FromArgb(120, 200, 255), Color.FromArgb(255, 147, 190) };

        public static void Avatar(Graphics g, Rectangle box, int seed)
        {
            var rows = Faces[seed % Faces.Length];
            int unit = Math.Max(1, box.Width / 11);
            int x = box.X + (box.Width - 11 * unit) / 2, y = box.Y + (box.Height - 10 * unit) / 2;
            using (var brush = new SolidBrush(Colors[seed / Faces.Length % Colors.Length]))
                for (int j = 0; j < rows.Length; j++)
                    for (int i = 0; i < rows[j].Length; i++)
                        if (rows[j][i] != '.')
                            g.FillRectangle(rows[j][i] == '+' ? Brushes.White : brush, x + i * unit, y + j * unit, unit, unit);
        }

        public static void Meter(Graphics g, Rectangle area, double percent, Color color)
        {
            const int cells = 25;
            int gap = Math.Max(2, area.Height / 6);
            using (var empty = new SolidBrush(Theme.Line))
            using (var full = new SolidBrush(color))
            using (var shine = new SolidBrush(Color.FromArgb(70, Color.White)))
                for (int i = 0; i < cells; i++)
                {
                    int x = area.Left + i * (area.Width + gap) / cells;
                    int width = area.Left + (i + 1) * (area.Width + gap) / cells - gap - x;
                    g.FillRectangle(empty, x, area.Y, width, area.Height);
                    double fraction = percent * cells / 100 - i;
                    if (fraction <= 0) continue;
                    int filled = Math.Max(1, (int)Math.Round(width * Math.Min(1, fraction)));
                    g.FillRectangle(full, x, area.Y, filled, area.Height);
                    g.FillRectangle(shine, x, area.Y, filled, gap);
                }
        }

        // Draw once at device scale. The skyline is blitted without filtering on resize.
        public static Bitmap Skyline(int pixel)
        {
            var image = new Bitmap(154 * pixel, 48 * pixel);
            using (var g = Graphics.FromImage(image))
            using (var brush = new SolidBrush(Theme.Muted))
            {
                g.ScaleTransform(pixel, pixel);
                var random = new Random(72);
                for (int i = 0; i < 37; i++)
                {
                    int x = random.Next(6, 146), y = random.Next(2, 36);
                    brush.Color = i % 4 == 0 ? Theme.Accent : Theme.Line;
                    g.FillRectangle(brush, x, y, 1, 1);
                    if (i % 7 != 0) continue;
                    g.FillRectangle(brush, x - 1, y, 3, 1);
                    g.FillRectangle(brush, x, y - 1, 1, 3);
                }
                for (int y = -12; y <= 12; y++)
                {
                    if (y == 4 || y == 8 || y == 11) continue;
                    int radius = (int)Math.Sqrt(155 - y * y);
                    brush.Color = y < -5 ? Color.FromArgb(255, 216, 149) : y < 1 ? Theme.Warning :
                        y < 6 ? Color.FromArgb(255, 132, 157) : Color.FromArgb(219, 103, 178);
                    g.FillRectangle(brush, 91 - radius, 21 + y, 2 * radius + 1, 1);
                }
                for (int x = 0; x < 154; x++)
                {
                    int peak = Math.Max(27 - Math.Abs(x - 56), 20 - Math.Abs(x - 109));
                    int h = Math.Max(peak, Math.Max(15 - Math.Abs(x - 32), 12 - Math.Abs(x - 84) / 2));
                    h = Math.Max(0, h + random.Next(2));
                    brush.Color = x < 56 || (x > 84 && x < 109) ? Color.FromArgb(101, 84, 173) : Color.FromArgb(64, 62, 126);
                    g.FillRectangle(brush, x, 48 - h, 1, h);
                    if (h > 21 && x < 57) g.FillRectangle(Brushes.Lavender, x, 48 - h, 1, random.Next(1, 4));
                    int ridge = Math.Min(Math.Min(x, 153 - x), 10 + (int)(4 * Math.Sin(x * 0.12)) + random.Next(3));
                    brush.Color = Color.FromArgb(47, 49, 100);
                    g.FillRectangle(brush, x, 48 - ridge, 1, ridge);
                }
                brush.Color = Color.FromArgb(26, 32, 64);
                for (int x = 5; x < 149; x += random.Next(3, 7))
                {
                    int h = random.Next(5, 12) + Math.Max(0, 15 - Math.Min(Math.Abs(x - 22), Math.Abs(x - 129)));
                    g.FillRectangle(brush, x, 48 - h, 1, h);
                    for (int y = 2; y < h; y++)
                    {
                        int radius = (y + y % 4) / 4;
                        g.FillRectangle(brush, x - radius, 48 - h + y, radius * 2 + 1, 1);
                    }
                }
            }
            return image;
        }
    }
}
