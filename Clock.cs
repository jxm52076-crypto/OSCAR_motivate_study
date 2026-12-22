using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Serialization;

namespace Bamboo
{
    public class Day
    {
        public string Date;
        public long Milliseconds;
        public string Note;
    }

    public enum Mode { Running, Paused, Finished }

    public class Journal
    {
        public List<Day> Days = new List<Day>();
        public string Today;
        public long Session;
        public Mode State;
        public bool Pinned;
        public int IdleMinutes = 5;

        public Day GetOrCreate(string key)
        {
            Day day = Days.Find(d => d.Date == key);
            if (day == null)
            {
                day = new Day { Date = key };
                Days.Add(day);
            }
            return day;
        }

        public void SetNote(string key, string text)
        {
            Day day = GetOrCreate(key);
            day.Note = string.IsNullOrWhiteSpace(text) ? null : text;
            if (day.Note == null && day.Milliseconds == 0) Days.Remove(day);
        }

        public static Journal Load(string path)
        {
            if (!File.Exists(path)) return new Journal();
            using (var file = File.OpenRead(path))
            {
                var data = (Journal)new XmlSerializer(typeof(Journal)).Deserialize(file);
                if (data.IdleMinutes < 1 || data.IdleMinutes > 60) data.IdleMinutes = 5;
                return data;
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var file = File.Create(temp))
                new XmlSerializer(typeof(Journal)).Serialize(file, this);
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
    }

    public class StudyClock
    {
        public readonly Journal Data;
        public long Idle { get; private set; }
        public long Limit { get { return Data.IdleMinutes * 60000L; } }
        public bool IsIdle { get { return Idle >= Limit; } }
        public long Total { get { return ForDay(Data.Today) + Data.Session; } }

        private long previous;
        private DateTime lastDate;

        public StudyClock(Journal data, DateTime now, long tick, long idle)
        {
            Data = data;
            previous = tick;
            lastDate = now.Date;
            RollOver(Key(now));
            Idle = idle;
        }

        public static string Key(DateTime date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public long ForDay(string key)
        {
            Day day = Data.Days.Find(d => d.Date == key);
            return day == null ? 0 : day.Milliseconds;
        }

        private void Commit()
        {
            if (Data.Session > 0 && Data.Today != null)
            {
                Data.GetOrCreate(Data.Today).Milliseconds += Data.Session;
            }
            Data.Session = 0;
        }

        private void RollOver(string date)
        {
            if (Data.Today == date) return;
            Commit();
            Data.Today = date;
        }

        public void Reset() { Data.Session = 0; }
        public void Finish() { Commit(); Data.State = Mode.Finished; }

        public void Sample(DateTime now, long tick, long idle, bool blocked)
        {
            // Count only the portion before the idle threshold and after fresh input.
            // Large gaps can be suspend/resume or an unresponsive desktop.
            long elapsed = tick - previous;
            long head = 0, tail = 0;
            if (!blocked && Data.State == Mode.Running && elapsed > 0 && elapsed <= 5000)
            {
                head = Math.Min(elapsed, Math.Max(0, Limit - Idle));
                if (idle < elapsed) tail = Math.Min(elapsed - head, idle);
            }

            if (lastDate != now.Date)
            {
                long split = Math.Max(0, elapsed - (long)now.TimeOfDay.TotalMilliseconds);
                long before = Math.Min(head, split) + Math.Max(0, split - (elapsed - tail));
                Data.Session += before;
                RollOver(Key(now));
                Data.Session += head + tail - before;
                lastDate = now.Date;
            }
            else Data.Session += head + tail;

            previous = tick;
            Idle = idle;
        }

        public static string Display(long ms, bool full)
        {
            long s = ms / 1000;
            string prefix = full || s >= 3600 ? (s / 3600).ToString("00") + ":" : "";
            return prefix + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00");
        }
    }
}
