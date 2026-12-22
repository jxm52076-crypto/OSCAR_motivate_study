using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Bamboo
{
    class Tests
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Failed: " + name);
            Console.WriteLine("PASS " + name);
        }
        static void TestClock()
        {
            var day = new DateTime(2026,12,22,20,10,0);
            var data = new Journal();
            var clock = new StudyClock(data,day,0,0);
            for (int i=1;i<=360;i++) clock.Sample(day.AddSeconds(i),i*1000,i*1000,false);
            Check(clock.IsIdle && clock.Total == 300000,"5 min cutoff");
            clock.Sample(day.AddSeconds(361),361000,600,false);
            Check(!clock.IsIdle && clock.Total == 300600,"resume on activity");
            data.State = Mode.Paused;
            clock.Sample(day.AddSeconds(362),362000,0,false);
            Check(clock.Total == 300600,"manual pause");
            data.State = Mode.Running;
            clock.Sample(day.AddSeconds(363),363000,0,true);
            clock.Sample(day.AddSeconds(800),800000,0,false);
            Check(clock.Total == 300600,"lock and suspend");
            clock.Finish();
            Check(clock.Total==300600 && data.Session==0 && data.State==Mode.Finished,"commit");
            data.State=Mode.Running;
            clock.Sample(day.AddSeconds(801),801000,0,false);
            clock.Reset();
            Check(clock.Total==300600,"reset keeps committed sessions");
            var night = day.Date.AddDays(1).AddMilliseconds(-400);
            clock = new StudyClock(data,night,0,0);
            clock.Sample(night.AddSeconds(1),1000,0,false);
            Check(clock.Total==600 && clock.ForDay("2026-12-22")==301000,"midnight");
            Check(StudyClock.Display(3601000,false)=="01:00:01","hour format");
        }
        static Window win;
        static void Press(string id)
        {
            ((Button)win.FindName(id)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            win.UpdateLayout();
        }
        static void Snapshot(string name)
        {
            win.UpdateLayout();
            var root = (FrameworkElement)win.Content;
            var image = new RenderTargetBitmap(900,675,144,144,PixelFormats.Pbgra32);
            image.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using(var stream=File.Create("tests/" + name + ".png")) enc.Save(stream);
        }
        static void TestCalendar(string path)
        {
            DateTime now = DateTime.Today;
            var editor = (TextBox)win.FindName("Note");
            var grid = (UniformGrid)win.FindName("Dates");
            var dayTotal = (TextBlock)win.FindName("DayTotal");
            Press("History");
            long session = Journal.Load(path).Session;
            Check(dayTotal.Text==StudyClock.Display(session,true),"include open session once");
            editor.Text="复习笔记 & <练习>";
            Press("SaveNote");
            var saved = Journal.Load(path);
            Check(saved.Session==session && saved.GetOrCreate(saved.Today).Note==editor.Text,"note on open session");
            Check(saved.Days.Count(d => d.Date==saved.Today)==1,"no duplicate day");
            Press("Previous");
            DateTime prev = now.AddMonths(-1);
            Check(grid.Children.OfType<Button>().Count()==DateTime.DaysInMonth(prev.Year,prev.Month),"previous month");
            editor.Text="上个月补记";
            Press("Today");
            Check(Journal.Load(path).GetOrCreate(StudyClock.Key(prev)).Note=="上个月补记","switch autosave");
            Press("Previous");
            Check(editor.Text=="上个月补记","reopen note");
            editor.Text="";
            Press("SaveNote");
            Check(!Journal.Load(path).Days.Any(d => d.Date==StudyClock.Key(prev)),"clear note-only day");
            Press("Next");
            if (now.Day > 1)
            {
                Button yesterday=grid.Children.OfType<Button>().Single(b => (string)b.Tag==StudyClock.Key(now.AddDays(-1)));
                yesterday.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(dayTotal.Text=="04:00:00","select historical date");
                editor.Text="项目  3 小时\r\n八股  1 小时";
                Press("SaveNote");
                Snapshot("calendar");
                var record = Journal.Load(path).GetOrCreate(StudyClock.Key(now.AddDays(-1)));
                Check(record.Note.Replace("\r","")=="项目  3 小时\n八股  1 小时" && record.Milliseconds==14400000,"multiline note and unchanged time");
                editor.Text="";
                Press("Done");
                record=Journal.Load(path).GetOrCreate(StudyClock.Key(now.AddDays(-1)));
                Check(record.Note==null && record.Milliseconds==14400000,"clear note keeps hours");
            }
            else Press("Done");
        }

        [STAThread]
        static int Main()
        {
            try
            {
                TestClock();
                Windows.SetProcessDPIAware();
                var app = new Application();
                var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".xml");
                try {
                    var demo = new Journal{Session=754000,Today=StudyClock.Key(DateTime.Today)};
                    for(int n=1;n<DateTime.Today.Day;n++)
                    {
                        if(n%4==0) continue;
                        string key=StudyClock.Key(DateTime.Today.AddDays(-n));
                        demo.GetOrCreate(key).Milliseconds=n==1 ? 14400000 : 60000 * ((n*113)%345+15);
                        if(n%3==0) demo.SetNote(key,"练习");
                    }
                    demo.Save(path);
                    var desktop = new Desktop(path);
                    win = desktop.Win;
                    win.ShowActivated=false;
                    win.ShowInTaskbar=false;
                    win.Show();
                    win.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                    Snapshot("preview");
                    Press("Pause");
                    Check(Journal.Load(path).State==Mode.Paused,"pause and persist");
                    Press("Settings"); Snapshot("options"); Press("CancelOptions");
                    TestCalendar(path);
                    Press("Reset"); Press("Cancel");
                    Check(Journal.Load(path).Session>=754000,"cancel reset");
                    Press("Finish"); Snapshot("finish"); Press("Confirm");
                    Check(Journal.Load(path).Days.Count(d=>d.Date==demo.Today)==1 && Journal.Load(path).State==Mode.Running,"finish and restart");
                    Press("Finish"); Press("AfterFinish");
                    var editor=(TextBox)win.FindName("Note");
                    Check(editor.IsVisible && editor.Text=="复习笔记 & <练习>","finish shortcut keeps note");
                    editor.Text="修改后的备注";
                    Press("Done");
                    Press("Pin"); Check(win.Topmost,"pin");
                    Press("Settings");
                    ((ComboBox)win.FindName("Minutes")).SelectedIndex = 59;
                    Press("Save");
                    Check(Journal.Load(path).IdleMinutes==60,"idle preference");
                    Check(((TextBlock)win.FindName("IdleValue")).Text.EndsWith("60:00"),"60 min threshold layout");
                    Press("Pin"); Press("History");
                    ((TextBox)win.FindName("Note")).Text="退出时保存";
                    win.Close();
                    var last=Journal.Load(path);
                    Check(!last.Pinned && last.GetOrCreate(last.Today).Milliseconds>=754000 && last.GetOrCreate(last.Today).Note=="退出时保存","close and reload");
                } finally {
                    File.Delete(path); File.Delete(path+".bak");
                }
                return 0;
            }
            catch(Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
