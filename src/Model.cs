using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace ShiDian {
    public class Entry {
        public string Text = "";
        public bool Done;
        public Entry() {}
        public Entry(string text, bool done = false) { Text = text; Done = done; }
    }

    public class Plan {
        public string Name;
        public string Text;
        public Plan() {}
        public Plan(string name, string text) { Name = name; Text = text; }
    }

    public class Day {
        public string Date;
        public int OvernightEnd = -1;
        [XmlIgnore] public DateTime CalendarDate { get { return DateTime.ParseExact(Date,"yyyy-MM-dd",CultureInfo.InvariantCulture); } }
        public Day Copy() {
            return new Day {Date=Date,OvernightEnd=OvernightEnd,Rows=Rows.Select(r=>new Entry(r.Text,r.Done)).ToList()};
        }
        public List<Entry> Rows = new List<Entry>();
        [XmlIgnore] public string Text { get { return string.Join("\r\n", Rows.Select(r => r.Text)); } }

        public void Update(string source, bool preserve) {
            string[] lines = source.Replace("\r\n", "\n").Replace('\r','\n').Split('\n');
            var next = lines.Select(s => new Entry(s)).ToList();
            if (preserve) {
                // Match whole lines first, then edited descriptions within the same time slot.
                var used = new HashSet<Entry>();
                var matched = new HashSet<Entry>();
                foreach (bool exact in new [] {true, false}) {
                    var pool = new Dictionary<string, Queue<Entry>>();
                    foreach (var old in Rows.Where(r => !used.Contains(r))) {
                        string key = exact ? old.Text.Trim() : Slot.Parse(old.Text).Key;
                        if (string.IsNullOrEmpty(key)) continue;
                        if (!pool.ContainsKey(key)) pool[key] = new Queue<Entry>();
                        pool[key].Enqueue(old);
                    }
                    foreach (var row in next.Where(r => !matched.Contains(r))) {
                        string key = exact ? row.Text.Trim() : Slot.Parse(row.Text).Key;
                        Queue<Entry> queue;
                        if (!string.IsNullOrEmpty(key) && pool.TryGetValue(key, out queue) && queue.Count > 0) {
                            Entry old = queue.Dequeue();
                            row.Done = old.Done && Slot.Parse(old.Text).HasTask && Slot.Parse(row.Text).HasTask;
                            used.Add(old);
                            matched.Add(row);
                        }
                    }
                }
            }
            Rows = next;
        }

        public List<Slot> Slots() {
            var result = new List<Slot>();
            for (int i=0; i<Rows.Count; i++) {
                if (string.IsNullOrWhiteSpace(Rows[i].Text)) continue;
                Slot s = Slot.Parse(Rows[i].Text);
                s.Index = i;
                s.Entry = Rows[i];
                result.Add(s);
            }
            return result;
        }

        // A final overnight block belongs to the day on which it started.
        [XmlIgnore] public DateTime Expires {
            get {
                var last = Slots().LastOrDefault();
                int extra = OvernightEnd >= 0 ? OvernightEnd : last != null && last.Start > last.End ? last.End : 0;
                return DateTime.ParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1).AddMinutes(extra);
            }
        }
    }

    public class Slot {
        static readonly Regex Pattern = new Regex(
            @"^\s*(?<a>\d{1,2})(?:[:：](?<b>\d{1,2}))?\s*(?:[-—–－~～至到]|->)\s*(?<c>\d{1,2})(?:[:：](?<d>\d{1,2}))?(?!\d|[:：]\d)\s*(?<text>.*)$",
            RegexOptions.Compiled);
        public int Start = -1, End = -1, Index;
        public string Title;
        public Entry Entry;
        public bool HasTask { get { return !string.IsNullOrWhiteSpace(Title); } }
        public bool Completed { get { return HasTask && Entry!=null && Entry.Done; } }
        public string Key { get { return Start < 0 ? null : Start + "-" + End; } }
        public bool Active(DateTime now) {
            int m = now.Hour * 60 + now.Minute;
            return Start >= 0 && (End < Start ? m >= Start || m < End : m >= Start && m < End);
        }
        public static Slot Parse(string line) {
            var slot = new Slot { Title = line.Trim() };
            var match = Pattern.Match(line);
            if (!match.Success) return slot;
            Func<string,int> number = k => {
                int value;
                return int.TryParse(match.Groups[k].Value, out value) ? value : 0;
            };
            int a = number("a"), b = number("b"), c = number("c"), d = number("d");
            if (a > 23 || b > 59 || c > 24 || d > 59 || (c == 24 && d > 0) || (a == c && b == d)) return slot;
            slot.Start = 60*a + b;
            slot.End = 60*c + d;
            slot.Title = match.Groups["text"].Value.Trim();
            return slot;
        }
        static string Clock(int minutes, bool full) {
            return (minutes / 60).ToString("00") + (full ? ":" + (minutes % 60).ToString("00") : "");
        }
        public string Time(bool full) {
            return Start < 0 ? "" : Clock(Start, full) + " – " + Clock(End, full);
        }
    }

    public class State {
        public const string BuiltIn = "默认作息";
        public static readonly string Initial = string.Join("\r\n", Enumerable.Range(7,16).Select(i => i + "-" + (i+1))) + "\r\n23-7:00 睡觉";
        internal static readonly Plan[] SystemPlans={
            new Plan(BuiltIn,Initial),
            new Plan("标准作息","7-7:30 起床洗漱\r\n7:30-8 早餐\r\n8-9\r\n9-10\r\n10-11\r\n11-12\r\n12-13 午餐\r\n13-14 午休\r\n14-15\r\n15-16\r\n16-17\r\n17-18\r\n18-19 晚餐\r\n19-20\r\n20-21\r\n21-22\r\n22-23 放松\r\n23-7 睡觉"),
            new Plan("大时间块","7-9 晨间安排\r\n9-12 上午安排\r\n12-14 午餐午休\r\n14-18 下午安排\r\n18-19 晚餐\r\n19-22 晚间安排\r\n22-23 放松\r\n23-7 睡觉")
        };
        public string DefaultName = BuiltIn;
        public bool SystemDefault;
        public string Display = "";
        public string ShortcutKeys = "QWE";
        public int[] CustomKeys;
        public bool Compact;
        public int Opacity = 66;
        public List<Plan> Plans = new List<Plan>();
        public List<Day> Days = new List<Day>();
        [XmlIgnore] public Day Today;
        public IEnumerable<Plan> AllPlans() { return Plans.Concat(SystemPlans); }
        public Plan DefaultPlan() {
            var personal=Plans.FirstOrDefault(p=>p.Name==DefaultName);
            var system=SystemPlans.FirstOrDefault(p=>p.Name==DefaultName);
            return (SystemDefault?system:personal) ?? personal ?? system ?? Plans.FirstOrDefault() ?? SystemPlans[0];
        }
        public void SetDefault(Plan plan) {
            DefaultName=plan.Name;
            SystemDefault=SystemPlans.Contains(plan);
        }
        public void RemovePlan(Plan plan) {
            bool wasDefault=DefaultPlan()==plan;
            if(Plans.Remove(plan) && wasDefault) SetDefault(Plans.FirstOrDefault() ?? SystemPlans[0]);
        }
        public static string DateKey(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        public Day Preview(DateTime date) {
            var key=DateKey(date);
            var existing=Days.FirstOrDefault(d=>d.Date==key);
            if(existing!=null) return existing;
            var fresh=new Day {Date=key};
            fresh.Update(DefaultPlan().Text,false);
            return fresh;
        }
        public void Commit(Day day) {
            var existing=Days.FirstOrDefault(d=>d.Date==day.Date);
            if(existing==null) Days.Add(day);
            else if(existing!=day) existing.Rows=day.Rows;
        }
        public bool SelectDay(DateTime now) {
            var previous = Today;
            var prior=Preview(now.AddDays(-1));
            if(now < prior.Expires) {
                Today=prior;
                if(prior.OvernightEnd<0) prior.OvernightEnd=(int)prior.Expires.TimeOfDay.TotalMinutes;
            } else Today=Preview(now);
            Commit(Today);
            return previous != Today;
        }
    }

    public class Store {
        readonly string path;
        readonly XmlSerializer serializer = new XmlSerializer(typeof(State));
        public Store(string directory) { path = Path.Combine(directory, "state.xml"); }
        public State Load() {
            if (!File.Exists(path) && !File.Exists(path + ".bak")) return new State();
            try { return Read(path); }
            catch {
                var backup = Read(path + ".bak");
                if (File.Exists(path)) File.Move(path, path + ".damaged-" + DateTime.UtcNow.Ticks);
                return backup;
            }
        }
        State Read(string file) {
            using (var input = File.OpenRead(file)) return (State)serializer.Deserialize(input);
        }
        public string Folder { get { return Path.GetDirectoryName(path); } }
        internal void Export(State state,string file) {
            var copy=new State {Days=state.Days,Plans=state.Plans,DefaultName=state.DefaultName,SystemDefault=state.SystemDefault};
            if(Path.GetFileName(file).StartsWith("state.xml",StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetExtension(file),".xml",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请另选一个 XML 文件名，避免覆盖程序数据。");
            using(var buffer=new MemoryStream()) {
                serializer.Serialize(buffer,copy);
                File.WriteAllBytes(file,buffer.ToArray());
            }
        }
        internal State ReadBackup(string file) {
            State data;
            var options=new System.Xml.XmlReaderSettings {DtdProcessing=System.Xml.DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=32*1024*1024};
            using(var stream=File.OpenRead(file))
            using(var reader=System.Xml.XmlReader.Create(stream,options)) data=(State)serializer.Deserialize(reader);
            if(data.Days==null || data.Days.Count==0 || data.Plans==null ||
                data.Days.Any(d=>d==null || d.Rows==null || d.Rows.Any(r=>r==null || r.Text==null) ||
                    d.OvernightEnd < -1 || d.OvernightEnd>1439 || d.CalendarDate==DateTime.MaxValue.Date) ||
                data.Days.Select(d=>d.Date).Distinct().Count()!=data.Days.Count ||
                data.Plans.Any(p=>p==null || string.IsNullOrWhiteSpace(p.Name) || p.Text==null) ||
                data.Plans.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=data.Plans.Count)
                throw new InvalidDataException("备份中的日期、日程或模板无效。");
            foreach(var plan in data.Plans) plan.Text=plan.Text.Replace("\r\n","\n").Replace("\n","\r\n");
            return data;
        }
        internal void Restore(State state,State data,DateTime now) {
            data.Display=state.Display;data.Compact=state.Compact;data.Opacity=state.Opacity;
            data.ShortcutKeys=state.ShortcutKeys;data.CustomKeys=state.CustomKeys;
            data.SelectDay(now);
            Export(state,Path.Combine(Folder,"before-import-"+DateTime.UtcNow.Ticks+".xml"));
            Save(data);
            state.Days=data.Days;state.Today=data.Today;state.Plans=data.Plans;
            state.DefaultName=data.DefaultName;state.SystemDefault=data.SystemDefault;
        }
        public void Save(State state) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var output = File.Create(temp)) serializer.Serialize(output, state);
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
    }
}
