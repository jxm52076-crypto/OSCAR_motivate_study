using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Bamboo
{
    partial class Desktop
    {
        DateTime selected;
        TextBlock todayCell;
        long monthBase;
        bool currentMonth, dirty, loading;
        bool CalendarOpen { get { return Get<Border>("Records").Visibility == Visibility.Visible; } }
        TextBox Editor { get { return Get<TextBox>("Note"); } }
        static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

        void SetupCalendar()
        {
            Btn("History").Click += delegate { Tick(); OpenCalendar(DateTime.Today); };
            Btn("AfterFinish").Click += delegate {
                CloseSheet();
                OpenCalendar(DateTime.ParseExact(dialogDay,"yyyy-MM-dd",CultureInfo.InvariantCulture));
                Editor.Focus();
                Editor.CaretIndex = Editor.Text.Length;
            };
            Btn("Previous").Click += delegate { SelectDate(selected.AddMonths(-1)); };
            Btn("Next").Click += delegate { SelectDate(selected.AddMonths(1)); };
            Btn("Today").Click += delegate { SelectDate(DateTime.Today); };
            Btn("SaveNote").Click += delegate { SaveDraft(); };
            Editor.TextChanged += delegate {
                Get<TextBlock>("Hint").Visibility = Editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (loading) return;
                dirty = true;
                Btn("SaveNote").Content = "保存备注";
            };
            Win.PreviewKeyDown += (s,e) => {
                if (CalendarOpen && e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    SaveDraft();
                    e.Handled = true;
                }
            };
        }

        void OpenCalendar(DateTime date)
        {
            Show("Records");
            SelectDate(date);
        }

        bool SaveDraft()
        {
            if (!dirty) return true;
            string key = StudyClock.Key(selected);
            var existing = data.Days.Find(d => d.Date == key);
            string old = existing == null ? null : existing.Note;
            try
            {
                System.Xml.XmlConvert.VerifyXmlChars(Editor.Text);
                data.SetNote(key,Editor.Text);
                if (!Save())
                {
                    data.SetNote(key,old);
                    return false;
                }
            }
            catch (System.Xml.XmlException)
            {
                MessageBox.Show(Win,"备注含有无法保存的控制字符，请删除后再试。","学习备注");
                return false;
            }
            dirty = false;
            Btn("SaveNote").Content = "已保存";
            DrawMonth();
            return true;
        }

        void SelectDate(DateTime date)
        {
            if (!SaveDraft()) return;
            selected = date > DateTime.Today ? DateTime.Today : date;
            string key = StudyClock.Key(selected);
            Day item = data.Days.Find(d => d.Date == key);
            loading = true;
            Editor.Text = item == null ? "" : item.Note ?? "";
            Editor.IsUndoEnabled = false;
            Editor.IsUndoEnabled = true;
            loading = false;
            Btn("SaveNote").Content = "保存备注";
            DrawMonth();
        }

        static string ShortTime(long ms)
        {
            if (ms == 0) return "";
            if (ms < 60000) return "<1分";
            return string.Format("{0}:{1:00}",ms/3600000, ms/60000%60);
        }

        void DrawMonth()
        {
            DateTime first = new DateTime(selected.Year,selected.Month,1);
            int offset = ((int)first.DayOfWeek + 6) % 7;
            int count = DateTime.DaysInMonth(first.Year,first.Month);
            string prefix = StudyClock.Key(first).Substring(0,7);
            currentMonth = data.Today.StartsWith(prefix,StringComparison.Ordinal);
            monthBase = data.Days.Where(d => d.Date.StartsWith(prefix,StringComparison.Ordinal)).Sum(d => d.Milliseconds);
            Label("Month",first.ToString("yyyy 年 M 月",Chinese));
            Label("DayTitle",selected.ToString("M月d日  ddd",Chinese));
            Btn("Previous").IsEnabled = first > DateTime.MinValue;
            Btn("Next").IsEnabled = first < new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);
            var dates = Get<UniformGrid>("Dates");
            dates.Children.Clear();
            dates.Rows = (count + offset + 6)/7;
            todayCell = null;
            for (int i=0; i<offset; i++) dates.Children.Add(new Border());
            for (int day=1;day<=count;day++) dates.Children.Add(DateButton(first.AddDays(day-1)));
            UpdateTotals();
        }

        Button DateButton(DateTime date)
        {
            string key = StudyClock.Key(date);
            Day item = data.Days.Find(d => d.Date == key);
            bool today = key == data.Today, chosen = date == selected;
            long ms = today ? clock.Total : item == null ? 0 : item.Milliseconds;
            bool noted = item != null && !string.IsNullOrEmpty(item.Note);
            var button = new Button {
                Tag = key, Margin = new Thickness(1), IsEnabled = date <= DateTime.Today,
                Background = chosen ? Color("#34735A") : ms > 0 ? LiveBg : Brushes.Transparent,
                BorderBrush = today ? Live : Brushes.Transparent,
                ToolTip = noted ? item.Note : null
            };
            var grid = new Grid { Width = 40, Height = 36 };
            grid.Children.Add(new TextBlock {
                Text = date.Day.ToString(), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top, Foreground = chosen ? Brushes.White : Color("#304E40"),
                FontWeight = today || chosen ? FontWeights.Bold : FontWeights.Normal
            });
            var duration = new TextBlock {
                Text = ShortTime(ms), FontSize = 12, FontFamily = new FontFamily("Consolas"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Foreground = chosen ? Brushes.White : Color("#376946")
            };
            grid.Children.Add(duration);
            if (today) todayCell = duration;
            if (noted) grid.Children.Add(new Ellipse {
                Width = 5, Height = 5, Fill = Color(chosen ? "#FFE19B" : "#D49832"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0,5,2,0)
            });
            button.Content = grid;
            button.Click += delegate { SelectDate(date); };
            System.Windows.Automation.AutomationProperties.SetName(button,key + " " + duration.Text + (noted ? " 有备注" : ""));
            return button;
        }

        void UpdateTotals()
        {
            string key = StudyClock.Key(selected);
            long ms = monthBase + (currentMonth ? data.Session : 0);
            Label("MonthTotal","月累计  " + StudyClock.Display(ms,true));
            Label("DayTotal",StudyClock.Display(key == data.Today ? clock.Total : clock.ForDay(key),true));
            if (todayCell != null) todayCell.Text = ShortTime(clock.Total);
        }
    }
}
