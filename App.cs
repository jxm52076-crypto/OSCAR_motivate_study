using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace Bamboo
{
    static class Windows
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Input { public uint Size, Tick; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Input info);
        [DllImport("kernel32.dll")] public static extern long GetTickCount64();
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        public static long Idle()
        {
            var info = new Input { Size = (uint)Marshal.SizeOf(typeof(Input)) };
            return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Tick) : uint.MaxValue;
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "BambooStudyTimer";
        static string Command { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\""; } }
        public static bool AutoStart
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && (string)key.GetValue(Name) == Command; }
            set
            {
                if (AutoStart == value) return;
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
            }
        }
    }

    partial class Desktop
    {
        public readonly Window Win;
        readonly Journal data;
        readonly StudyClock clock;
        readonly string path;
        readonly DispatcherTimer ticker = new DispatcherTimer();
        bool locked, suspended, resetting;
        long lastSave;
        string dialogDay;

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        T Get<T>(string name) where T: FrameworkElement { return (T)Win.FindName(name); }
        Button Btn(string id) { return Get<Button>(id); }
        void Label(string id, string value) { Get<TextBlock>(id).Text = value; }
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        static readonly Brush Live = Color("#469568"), Away = Color("#C08732"),
            LiveBg = Color("#E7E4EECF"), AwayBg = Color("#FFF0CF");

        public Desktop(string file)
        {
            path = file;
            data = Journal.Load(path);
            clock = new StudyClock(data, DateTime.Now, Windows.GetTickCount64(), Windows.Idle());
            using (var xml = Resource("Main.xaml")) Win = (Window)XamlReader.Load(xml);
            using (var stream = Resource("forest.png"))
                Get<Image>("Scene").Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            using (var stream = Resource("rabbit.ico"))
                Win.Icon = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            foreach (int n in Enumerable.Range(1,60))
                Get<ComboBox>("Minutes").Items.Add(n + " 分钟");
            SetPin();
            Btn("Pin").Click += delegate { data.Pinned = !data.Pinned; SetPin(); Save(); };
            Btn("Settings").Click += delegate {
                Get<ComboBox>("Minutes").SelectedIndex = data.IdleMinutes - 1;
                Get<CheckBox>("Startup").IsChecked = Windows.AutoStart;
                Show("Options");
            };
            Btn("Save").Click += delegate {
                try { Windows.AutoStart = Get<CheckBox>("Startup").IsChecked == true; }
                catch (Exception ex) { MessageBox.Show(Win, ex.Message, "无法修改自启设置"); return; }
                Tick();
                data.IdleMinutes = Get<ComboBox>("Minutes").SelectedIndex + 1;
                CloseSheet(); Save();
            };
            SetupCalendar();
            foreach (string id in new [] { "CancelOptions","Done","Cancel" })
                Btn(id).Click += delegate { CloseSheet(); };
            Btn("Pause").Click += delegate {
                Tick();
                data.State = data.State == Mode.Running ? Mode.Paused : Mode.Running;
                Save(); Render();
            };
            Btn("Reset").Click += delegate {
                Tick();
                if (data.Session == 0) return;
                resetting = true;
                Btn("AfterFinish").Visibility = Visibility.Collapsed;
                dialogDay = data.Today;
                Label("Question", "重置本次计时？");
                Label("Body", "本次时长将清零，已结束的学习记录会保留。");
                Btn("Confirm").Content = "重置";
                Btn("Cancel").Content = "取消";
                Show("Dialog");
            };
            Btn("Finish").Click += delegate {
                Tick();
                resetting = false;
                dialogDay = data.Today;
                Btn("AfterFinish").Visibility = Visibility.Visible;
                long duration = data.Session;
                clock.Finish();
                Save(); Render();
                Label("Question", "本次学习已结束");
                Label("Body", "本次专注    " + StudyClock.Display(duration,true) + "\n今日累计    " + StudyClock.Display(clock.Total,true));
                Btn("Confirm").Content = "开始下一次";
                Btn("Cancel").Content = "完成";
                Show("Dialog");
            };
            Btn("Confirm").Click += delegate {
                Tick();
                if (resetting) { if (dialogDay == data.Today) clock.Reset(); }
                else data.State = Mode.Running;
                Save(); CloseSheet();
            };
            Win.PreviewKeyDown += (s,e) => {
                if (e.Key == Key.Escape && Get<Grid>("Overlay").IsVisible)
                { CloseSheet(); e.Handled = true; }
            };
            ticker.Interval = TimeSpan.FromMilliseconds(250);
            ticker.Tick += delegate { Tick(); };
            Win.Closing += (sender,e) => { if (!SaveDraft()) e.Cancel = true; };
            Win.Closed += delegate {
                ticker.Stop();
                SystemEvents.SessionSwitch -= Session;
                SystemEvents.PowerModeChanged -= Power;
                Tick(); Save();
            };
            SystemEvents.SessionSwitch += Session;
            SystemEvents.PowerModeChanged += Power;
            lastSave = Windows.GetTickCount64();
            Render();
            ticker.Start();
        }

        void SetPin()
        {
            Win.Topmost = data.Pinned;
            Btn("Pin").Background = Color(data.Pinned ? "#FFE093" : "#EEFFFEF2");
            Btn("Pin").ToolTip = data.Pinned ? "取消置顶" : "窗口置顶";
            Btn("Pin").Content = data.Pinned ? "\uE77A" : "\uE718";
        }
        void Show(string name)
        {
            Get<Canvas>("Home").IsEnabled = false;
            Get<Grid>("Overlay").Visibility = Visibility.Visible;
            Get<Border>(name).Visibility = Visibility.Visible;
            Btn(name == "Options" ? "CancelOptions" : name == "Records" ? "Done" : "Cancel").Focus();
        }
        void CloseSheet()
        {
            if (!SaveDraft()) return;
            foreach (string id in new [] {"Options","Records","Dialog"}) Get<Border>(id).Visibility = Visibility.Collapsed;
            Get<Grid>("Overlay").Visibility = Visibility.Collapsed;
            Get<Canvas>("Home").IsEnabled = true;
            Render();
        }
        void Session(object sender, SessionSwitchEventArgs e)
        {
            Win.Dispatcher.BeginInvoke(new Action(delegate {
                if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect)
                { Tick(); locked = true; Save(); }
                if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.RemoteConnect)
                { Tick(); locked = false; }
            }));
        }
        void Power(object sender, PowerModeChangedEventArgs e)
        {
            Win.Dispatcher.BeginInvoke(new Action(delegate {
                if (e.Mode == PowerModes.Suspend) { Tick(); suspended = true; Save(); }
                if (e.Mode == PowerModes.Resume) { Tick(); suspended = false; }
            }));
        }
        void Tick()
        {
            long now = Windows.GetTickCount64();
            string oldDate = data.Today;
            clock.Sample(DateTime.Now, now, Windows.Idle(), locked || suspended);
            bool changedDay = oldDate != data.Today;
            if (changedDay && CalendarOpen) DrawMonth();
            bool recentActivity = data.State == Mode.Running && clock.Idle < clock.Limit + 16000;
            if (changedDay || (now - lastSave >= 15000 && (recentActivity || Get<Border>("Warning").IsVisible))) Save();
            if (Win.WindowState != WindowState.Minimized) Render();
        }
        bool Save()
        {
            lastSave = Windows.GetTickCount64();
            try { data.Save(path); Get<Border>("Warning").Visibility = Visibility.Collapsed; return true; }
            catch (Exception) { Get<Border>("Warning").Visibility = Visibility.Visible; return false; }
        }

        void Render()
        {
            bool running = data.State == Mode.Running, finished = data.State == Mode.Finished;
            bool active = running && !clock.IsIdle;
            Label("Time",StudyClock.Display(data.Session,false));
            string total = StudyClock.Display(clock.Total,true);
            Label("Total",total);
            if (CalendarOpen) UpdateTotals();
            Label("Status",finished ? "已结束" : !running ? "已暂停" : active ? "专注中" : "空闲 · 已自动暂停");
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill = active ? Live : Away;
            Get<Border>("Badge").Background = active ? LiveBg : AwayBg;
            long idleSeconds = Math.Min(clock.Idle,clock.Limit) / 1000;
            Label("IdleValue",string.Format("{0:00}:{1:00} / {2:00}:00",idleSeconds / 60, idleSeconds % 60, data.IdleMinutes));
            Get<Border>("Progress").Width = 202 * Math.Min(1.0,(double)clock.Idle/clock.Limit);
            Label("PauseIcon",running ? "\uE769" : "\uE768");
            Label("PauseText",running ? "暂停" : finished ? "开始" : "继续");
            Btn("Reset").IsEnabled = !finished;
            Btn("Finish").IsEnabled = !finished;
        }
    }

    class Program
    {
        [STAThread] static void Main()
        {
            Windows.SetProcessDPIAware();
            bool first;
            using (var single = new Mutex(true, @"Local\BambooStudyTimer_2026", out first))
            {
                if (!first) { MessageBox.Show("计时器已在运行，请从任务栏打开。","竹间自习"); return; }
                try
                {
                    var app = new Application();
                    var ui = new Desktop(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BambooStudyTimer","journal.xml"));
                    app.Run(ui.Win);
                }
                catch (Exception e) { MessageBox.Show(e.ToString(),"计时器遇到问题"); }
            }
        }
    }
}
