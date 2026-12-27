using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace NoGate
{
    // One minimum per UTC hour in the existing protected usage cache.
    internal sealed class UsageSample
    {
        public long Hour;
        public double Low;
        public long ResetTicks;
        public long SampleTicks;

        // Compare adjacent hourly readings of the same limiting window only.
        public static string Forecast(IEnumerable<UsageSample> samples, Quota quota)
        {
            if (!UsagePolicy.Usable(quota)) return "Estimate unavailable for this reading";
            var lowest = quota.Windows.Where(w => w.IsGeneral).OrderBy(w => w.Remaining).First();
            long reset = lowest.Reset.HasValue ? lowest.Reset.Value.ToUniversalTime().Ticks : 0;
            var recent = samples.OrderByDescending(p => p.Hour).Take(7).ToArray();
            if (recent.Length == 0 || recent[0].Hour != quota.CheckedAt.ToUniversalTime().Ticks / TimeSpan.TicksPerHour ||
                recent[0].Low != lowest.Remaining) return "Estimate needs a recent reading after the reset";
            var rates = new List<double>();
            for (int i = 1; i < recent.Length; i++)
            {
                var a = recent[i - 1];
                var b = recent[i];
                double hours = (a.SampleTicks - b.SampleTicks) / (double)TimeSpan.TicksPerHour;
                if (reset == 0 || a.ResetTicks != reset || b.ResetTicks != reset || b.Hour != a.Hour - 1 ||
                    hours < 0.25 || a.Low > b.Low) break;
                rates.Add((b.Low - a.Low) / hours);
            }
            if (rates.Count < 2) return "Estimate needs three consecutive hourly readings in one window";
            double rate = rates.Average();
            if (rate <= 0.01) return "Quota stable · No depletion estimate";
            double variation = Math.Sqrt(rates.Average(r => (r - rate) * (r - rate))) / rate;
            string confidence = rates.Count >= 4 && variation <= 0.25 ? "High" :
                rates.Count >= 3 && variation <= 0.6 ? "Medium" : "Low";
            double hoursLeft = lowest.Remaining / rate;
            string prediction = hoursLeft >= (lowest.Reset.Value - quota.CheckedAt).TotalHours
                ? "Reset expected before depletion" : "Estimated limit · " + quota.CheckedAt.AddHours(hoursLeft).ToString("MMM d, HH:mm");
            return prediction + "   ·   " + confidence + " confidence";
        }
        public static long HourNow { get { return DateTime.UtcNow.Ticks / TimeSpan.TicksPerHour; } }

        public static double?[] Series(IEnumerable<UsageSample> samples, DateTime utc, bool weekly)
        {
            int length = weekly ? 7 : 24;
            var values = new double?[length];
            foreach (var point in samples)
            {
                long age = utc.Ticks / TimeSpan.TicksPerHour - point.Hour;
                if (age < 0 || age >= 168) continue;
                if (weekly)
                {
                    var local = new DateTime(point.Hour * TimeSpan.TicksPerHour, DateTimeKind.Utc).ToLocalTime();
                    age = (utc.ToLocalTime().Date - local.Date).Days;
                }
                if (age < 0 || age >= length) continue;
                int index = length - 1 - (int)age;
                values[index] = Math.Min(values[index] ?? 100, point.Low);
            }
            return values;
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly Dictionary<Guid, List<UsageSample>> history = new Dictionary<Guid, List<UsageSample>>();

        private void RecordUsage(Guid id, Quota quota)
        {
            if (!quota.Remaining.HasValue || quota.IsRestricted || string.IsNullOrEmpty(quota.Email)) return;
            long hour = quota.CheckedAt.ToUniversalTime().Ticks / TimeSpan.TicksPerHour;
            List<UsageSample> list;
            if (!history.TryGetValue(id, out list)) history[id] = list = new List<UsageSample>();
            list.RemoveAll(p => p.Hour <= hour - 168 || p.Hour > hour);
            var current = list.FirstOrDefault(p => p.Hour == hour);
            var lowest = quota.Windows.Where(w => w.IsGeneral).OrderBy(w => w.Remaining).First();
            if (current == null) { current = new UsageSample { Hour = hour, Low = 100 }; list.Add(current); }
            if (lowest.Remaining <= current.Low)
            {
                current.Low = lowest.Remaining;
                current.ResetTicks = lowest.Reset.HasValue ? lowest.Reset.Value.ToUniversalTime().Ticks : 0;
                current.SampleTicks = quota.CheckedAt.ToUniversalTime().Ticks;
            }
        }

        private void ShowHistory()
        {
            var profile = SelectedProfile;
            if (profile == null) return;
            using (var dialog = new Form { Text = "Quota history", BackColor = Theme.Background, Icon = Icon,
                Font = Font, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(Px(616), Px(388)) })
            {
                var daily = new ActionButton("24 hours", false);
                var week = new ActionButton("7 days", false);
                var chart = new PaintPanel { BackColor = Theme.Surface };
                var caption = new Label();
                StyleLabel(caption, labelFont, Theme.Ink);
                caption.Text = profile.DisplayName;
                caption.SetBounds(Px(22), Px(15), Px(337), Px(40));
                daily.AutoSize = week.AutoSize = false;
                daily.SetBounds(Px(371), Px(15), Px(108), Px(39));
                week.SetBounds(Px(487), Px(15), Px(108), Px(39));
                chart.SetBounds(Px(20), Px(68), Px(576), Px(300));
                dialog.Controls.AddRange(new Control[] { caption, daily, week, chart });
                bool weekly = false;
                int hover = -1;
                Action<bool> show = value =>
                {
                    weekly = value;
                    daily.Enabled = value;
                    week.Enabled = !value;
                    hover = -1;
                    chart.Invalidate();
                };
                daily.Click += delegate { show(false); };
                week.Click += delegate { show(true); };
                chart.MouseMove += delegate(object sender, MouseEventArgs e)
                {
                    int cell = (int)Math.Floor((e.X - Px(18)) * (weekly ? 7.0 : 24) / (chart.Width - Px(36)));
                    if (hover != cell) { hover = cell; chart.Invalidate(); }
                };
                chart.MouseLeave += delegate { hover = -1; chart.Invalidate(); };
                chart.Paint += delegate(object sender, PaintEventArgs e)
                {
                    var g = e.Graphics;
                    DrawSurface(g, chart);
                    var now = DateTime.UtcNow;
                    List<UsageSample> samples;
                    if (!history.TryGetValue(profile.Id, out samples)) samples = new List<UsageSample>();
                    var series = UsageSample.Series(samples, now, weekly);
                    int count = series.Length, margin = Px(18), width = chart.Width - 2 * margin;
                    int baseline = Px(193), height = Px(128);
                    DrawText(g, "Lowest remaining quota", labelFont, new Rectangle(margin, Px(10), width, Px(30)), Theme.Ink);
                    string detail = "Hover over a bar for details";
                    for (int i = 0; i < count; i++)
                    {
                        int x = margin + i * width / count, w = margin + (i + 1) * width / count - x;
                        int age = count - 1 - i;
                        DateTime time = weekly ? now.ToLocalTime().Date.AddDays(-age) : now.AddHours(-age).ToLocalTime();
                        string label = time.ToString(weekly ? "ddd" : "HH");
                        if (hover == i) detail = time.ToString(weekly ? "ddd, MMM d" : "MMM d, HH':00'") + "   ·   " +
                            (series[i].HasValue ? series[i].Value.ToString("0.##") + "% remaining" : "No reading");
                        Theme.Box(g, new Rectangle(x + 2, baseline - height, w - 4, height), 4, Theme.Raised);
                        if (series[i].HasValue)
                        {
                            double value = series[i].Value;
                            int h = Math.Max(Px(3), (int)(height * value / 100));
                            Color tint = value <= preferences.Threshold ? Theme.Warning : weekly ? Theme.Violet : Theme.Accent;
                            Theme.Box(g, new Rectangle(x + 2, baseline - h, w - 4, h), 4, hover == i ? Theme.Ink : tint);
                            if (weekly) DrawText(g, Math.Floor(value) + "%", smallFont, new Rectangle(x, Px(40), w, Px(23)), tint, TextFormatFlags.HorizontalCenter);
                        }
                        if (weekly || i % 3 == 0 || i == count - 1)
                            DrawText(g, label, smallFont, new Rectangle(x, baseline + 3, w, Px(22)), Theme.Muted, TextFormatFlags.HorizontalCenter);
                    }
                    if (!series.Any(v => v.HasValue)) detail = "Waiting for the first successful quota check.";
                    DrawText(g, detail, smallFont, new Rectangle(margin, Px(221), width, Px(30)), Theme.Muted);
                    string estimate = Fresh(profile) ? UsageSample.Forecast(samples, Usage(profile)) : "Refresh usage to see an estimate";
                    DrawText(g, estimate, smallFont, new Rectangle(margin, Px(253), width, Px(30)), Theme.Accent);
                };
                show(false);
                PrepareDialog(dialog);
                dialog.ShowDialog(this);
            }
        }
    }
}
