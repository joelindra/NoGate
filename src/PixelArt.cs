using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace NoGate
{
    internal enum PixelGlyph { None, Privacy, Compact, Settings, Refresh, Switch, Cleanup, Download, Power, Gemini, Launch }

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

        private static readonly string[][] icons = {
            null,
            new[] { ".........", "...###...", ".##...##.", ".#..#..#.", "#..###..#", ".#..#..#.", ".##...##.", "...###...", "........." },
            new[] { ".........", "#########", "#.......#", "#.......#", "#..####.#", "#..####.#", "#.......#", "#########", "........." },
            new[] { "...###...", ".#######.", ".##...##.", "##..#..##", "##.###.##", "##..#..##", ".##...##.", ".#######.", "...###..." },
            new[] { "..####...", ".##..##.#", "##....###", ".....####", ".........", "####.....", "###....##", "#.##..##.", "...####.." },
            new[] { "......#..", ".......#.", ".########", ".......#.", "..#...#..", ".#.......", "########.", ".#.......", "..#......" },
            new[] { ".......##", "......##.", ".....##..", "...###...", "..##.##..", ".##...##.", ".#...##..", "##..##...", "#####...." },
            new[] { "....#....", "....#....", "....#....", ".#..#..#.", "..#.#.#..", "...###...", "....#....", "#.......#", "#########" },
            new[] { "....#....", "..#.#.#..", ".#..#..#.", "#...#...#", "#...#...#", "#.......#", ".#.....#.", "..#...#..", "...###..." },
            new[] { "....#....", "....#....", "...###...", "..#####..", "#########", "..#####..", "...###...", "....#....", "....#...." },
            new[] { ".........", "...#####.", "......##.", ".....#.#.", "....#..#.", "...#...#.", "..#......", ".#.......", "........." }
        };

        public static void DrawGlyph(Graphics g, PixelGlyph glyph, Rectangle box, Color color)
        {
            var rows = icons[(int)glyph];
            int unit = Math.Max(1, Math.Min(box.Width, box.Height) / rows.Length);
            int x = box.X + (box.Width - unit * rows.Length) / 2;
            int y = box.Y + (box.Height - unit * rows.Length) / 2;
            using (var brush = new SolidBrush(color))
                for (int row = 0; row < rows.Length; row++)
                    for (int col = 0; col < rows[row].Length; col++)
                        if (rows[row][col] == '#')
                            g.FillRectangle(brush, x + col * unit, y + row * unit, unit, unit);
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

        public static void Avatar(Graphics g, Rectangle box, int seed, Color? tint = null, bool blink = false, bool low = false)
        {
            var rows = Faces[seed % Faces.Length];
            int unit = Math.Max(1, box.Width / 11);
            int x = box.X + (box.Width - 11 * unit) / 2, y = box.Y + (box.Height - 10 * unit) / 2;
            using (var brush = new SolidBrush(tint ?? Colors[seed / Faces.Length % Colors.Length]))
                for (int j = 0; j < rows.Length; j++)
                    for (int i = 0; i < rows[j].Length; i++)
                        if (rows[j][i] != '.')
                            g.FillRectangle(rows[j][i] == '+' ? Brushes.White : brush, x + i * unit, y + j * unit, unit, unit);
            if (!blink && !low) return;
            using (var face = new SolidBrush(tint ?? Colors[seed / Faces.Length % Colors.Length]))
            using (var detail = new SolidBrush(Theme.Background))
            {
                g.FillRectangle(face, x + unit, y + unit * 4, unit * 9, unit * 4);
                for (int eye = 2; eye <= 7; eye += 5)
                    g.FillRectangle(detail, x + eye * unit, y + unit * 5, unit * 2, blink ? unit : unit * 2);
                if (low)
                {
                    g.FillRectangle(detail, x + 4 * unit, y + 7 * unit, 3 * unit, unit);
                    g.FillRectangle(detail, x + 3 * unit, y + 8 * unit, unit, unit);
                    g.FillRectangle(detail, x + 7 * unit, y + 8 * unit, unit, unit);
                }
            }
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

        // One cached panorama per theme. The header reveals more of its left edge
        // on wider windows, keeping the sun, reflections and trees at native size.
        public static Bitmap Skyline(float scale)
        {
            const int width = 540, height = 36, horizon = 27, sun = width - 79;
            var image = new Bitmap(width, height);
            using (var g = Graphics.FromImage(image))
            using (var brush = new SolidBrush(Theme.Background))
            {
                var random = new Random(72);
                g.Clear(Theme.Background);
                // Dusk bands and a warm glow just above the lake.
                for (int y = 4; y < horizon; y++)
                {
                    brush.Color = Color.FromArgb(4 * (y - 4), Theme.Violet);
                    g.FillRectangle(brush, 0, y, width, 1);
                    for (int band = 0; band < 5; band++)
                    {
                        int radius = (y - 3) * (7 - band);
                        brush.Color = Color.FromArgb((y - 3) * 2, Theme.Warning);
                        g.FillRectangle(brush, sun - radius, y, radius * 2, 1);
                    }
                }
                for (int i = 0; i < 140; i++)
                {
                    int x = random.Next(width), y = random.Next(2, 21);
                    brush.Color = i % 5 == 0 ? Theme.Accent : Color.FromArgb(140, Theme.Muted);
                    g.FillRectangle(brush, x, y, 1, 1);
                    if (i % 14 != 0) continue;
                    g.FillRectangle(brush, x - 1, y, 3, 1);
                    g.FillRectangle(brush, x, y - 1, 1, 3);
                }
                for (int y = -10; y <= 10; y++)
                {
                    if (y == 4 || y == 7 || y == 9) continue;
                    int r = (int)Math.Sqrt(109 - y * y);
                    brush.Color = y < -5 ? Color.FromArgb(255, 221, 154) : y < 0 ? Theme.Warning :
                        y < 5 ? Color.FromArgb(255, 139, 142) : Color.FromArgb(255, 108, 160);
                    g.FillRectangle(brush, sun - r, 16 + y, 2 * r + 1, 1);
                }
                for (int i = 0; i < 15; i++)
                {
                    int x = random.Next(width - 18), y = random.Next(10, 21);
                    brush.Color = Color.FromArgb(120, Theme.Violet);
                    g.FillRectangle(brush, x, y, random.Next(7, 26), 1);
                    g.FillRectangle(brush, x + 4, y - 1, random.Next(3, 11), 1);
                }
                // Faceted ridges, snow caps and overlapping foothills.
                var sunlit = Color.FromArgb((Theme.Line.R + Theme.Violet.R) / 2,
                    (Theme.Line.G + Theme.Violet.G) / 2, (Theme.Line.B + Theme.Violet.B) / 2);
                for (int x = 0; x < width; x++)
                {
                    int d = x - sun;
                    int ridge = (int)(8 + 3 * Math.Sin(x * 0.13) + 4 * Math.Sin(x * 0.055));
                    int peak = Math.Max(19 - Math.Abs(d + 48) * 2 / 3, 16 - Math.Abs(d - 43) * 2 / 3);
                    int reach = Math.Min(30, Math.Abs(d) / 2);
                    int h = Math.Max(0, Math.Min(reach, Math.Max(ridge, peak) + random.Next(-1, 2)));
                    bool lit = d < 0 ? d > -48 : d < 43;
                    brush.Color = peak >= ridge && lit ? sunlit : Theme.Line;
                    g.FillRectangle(brush, x, horizon - h, 1, h);
                    if (peak >= 15 && h > 14)
                    {
                        brush.Color = lit ? Color.FromArgb(250, 207, 227) : Theme.Violet;
                        g.FillRectangle(brush, x, horizon - h, 1, 1 + random.Next(3));
                    }
                    int near = Math.Max(0, Math.Min(reach - 2, (int)(6 + 4 * Math.Sin(x * 0.18)) + random.Next(2)));
                    brush.Color = Theme.Raised;
                    g.FillRectangle(brush, x, horizon - near, 1, near);
                }
                for (int y = 0; y < height - horizon; y++)
                {
                    brush.Color = y == 0 ? Theme.Line : Theme.Surface;
                    g.FillRectangle(brush, 0, horizon + y, width, 1);
                    for (int i = 0; i < 45; i++)
                    {
                        brush.Color = i % 3 == 0 ? Theme.Line : Theme.Raised;
                        g.FillRectangle(brush, random.Next(width), horizon + y, random.Next(2, 13), 1);
                    }
                    int r = 12 - y;
                    brush.Color = y % 2 == 0 ? Theme.Warning : Color.FromArgb(222, 111, 157);
                    g.FillRectangle(brush, sun - r + random.Next(-4, 4), horizon + y, 2 * r, 1);
                }
                for (int x = 2; x < width; x += random.Next(2, 6))
                {
                    int d = Math.Abs(x - sun);
                    if (d < 23) continue;
                    int y = Math.Min(height, horizon + (d - 18) / 4);
                    int h = Math.Min(d / 3, random.Next(5, 15) + (x > width - 24 ? 10 : 0));
                    brush.Color = Theme.Background;
                    g.FillRectangle(brush, x, y - h, 1, h);
                    for (int j = 2; j < h; j++)
                    {
                        int r = (j + j % 4) / 4;
                        g.FillRectangle(brush, x - r, y - h + j, r * 2 + 1, 1);
                    }
                    g.FillRectangle(brush, x - 3, y - 2, 7, 2);
                }
                using (var edge = new LinearGradientBrush(new Rectangle(width - 26, 0, 26, height),
                    Color.FromArgb(0, Theme.Background), Theme.Background, 0f))
                    g.FillRectangle(edge, width - 26, 0, 26, height);
            }
            // Rasterize once at the display DPI, including fractional scale factors.
            using (image)
            {
                var result = new Bitmap((int)Math.Round(width * 2 * scale), (int)Math.Round(height * 2 * scale));
                using (var g = Graphics.FromImage(result))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(image, 0, 0, result.Width, result.Height);
                }
                return result;
            }
        }
    }
}
