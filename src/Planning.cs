using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ShiDian {
    // Both speech rules and model adapters produce these calls. Only Draft.Apply writes to State.
    internal sealed class PlanCall {
        public string name, date, title, start, end, target, to_date;
        public bool? completed;
    }

    internal sealed class Draft {
        readonly State state;
        readonly Dictionary<string,Day> working=new Dictionary<string,Day>();
        readonly DateTime selected;
        public readonly List<string> Changes=new List<string>();
        public Day Focus {get; private set;}
        public Draft(State state,DateTime selected,IList<PlanCall> calls) {
            this.state=state;
            this.selected=selected;
            if(calls.Count==0 || calls.Count>30) throw new FormatException("一次请安排 1 至 30 个操作。");
            foreach(var call in calls) Plan(call);
        }
        Day Get(string date) {
            DateTime d=selected;
            if(!string.IsNullOrEmpty(date) && !DateTime.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d))
                throw new FormatException("日期应为年-月-日，请核对识别结果。");
            if(d<state.Today.CalendarDate) throw new FormatException("只能修改今天或之后的待办。");
            string key=State.DateKey(d);
            if(!working.ContainsKey(key)) working[key]=state.Preview(d).Copy();
            return working[key];
        }
        public Day Apply() {
            foreach(var day in working.Values) state.Commit(day);
            return Focus;
        }
        static string Clean(string text) {
            if(string.IsNullOrWhiteSpace(text) || text.Length>200 || text.Any(char.IsControl))
                throw new FormatException("请提供 1 至 200 字的单行任务名。");
            return System.Xml.XmlConvert.VerifyXmlChars(text.Trim());
        }
        static int Minute(string text,bool end) {
            if(end && text=="24:00") return 1440;
            if(text==null || !Regex.IsMatch(text,@"^([01]?\d|2[0-3]):[0-5]\d$")) throw new FormatException("请使用有效的 24 小时时间，例如 14:30。");
            return int.Parse(text.Split(':')[0])*60+int.Parse(text.Split(':')[1]);
        }
        static string Clock(int minutes) {return minutes/60+(minutes%60==0?"":":"+(minutes%60).ToString("00"));}
        static string Range(int a,int b) {return Clock(a)+"-"+Clock(b);}
        static void Remove(Day day,Slot slot) {
            if(slot.Start<0) day.Rows.RemoveAt(slot.Index);
            else day.Rows[slot.Index]=new Entry(Range(slot.Start,slot.End));
        }
        static string Put(Day day,int start,int end,string title,bool done) {
            if(start<0) {
                if(Slot.Parse(title).Start>=0) throw new FormatException("任务名包含时段，请将时间和任务名分开。");
                int last=day.Rows.Count;
                var tail=day.Slots().LastOrDefault();
                if(tail!=null && tail.Start>tail.End) last=tail.Index;
                day.Rows.Insert(last,new Entry(title,done));
                return title;
            }
            if(start==end) throw new FormatException("开始和结束时间不能相同。");
            string text=Range(start,end)+" "+title;
            var row=new Entry(text,done);
            var slots=day.Slots();
            int until=end<start?end+1440:end;
            if(slots.Any(s=>s.Start==start && s.End==end && s.Title==title))
                throw new FormatException(day.Date+" 已经有「"+text+"」。");
            var conflict=slots.Where(s=>s.Start>=0 && s.HasTask &&
                s.Start<until && start<(s.End<s.Start?s.End+1440:s.End)).ToList();
            // Split unassigned time slots, keeping any other tasks and their checkmarks.
            foreach(var s in slots.Where(s=>s.Start>=0 && !s.HasTask).Reverse()) {
                int b=s.End<s.Start?s.End+1440:s.End;
                if(s.Start>=until || b<=start) continue;
                day.Rows.RemoveAt(s.Index);
                if(b>until && until<1440) day.Rows.Insert(s.Index,new Entry(Range(until,s.End)));
                if(s.Start<start) day.Rows.Insert(s.Index,new Entry(Range(s.Start,start)));
            }
            var following=day.Slots().FirstOrDefault(s=>s.Start>start);
            day.Rows.Insert(following==null?day.Rows.Count:following.Index,row);
            return text+(conflict.Count==0?"":"  ⚠ 与「"+conflict[0].Entry.Text+"」重叠，保留两项");
        }
        void Plan(PlanCall call) {
            var day=Get(call.date);
            Slot source=null;
            string old=null;
            if(call.name!="add_task") {
                string target=Clean(call.target);
                var found=day.Slots().Where(s=>s.Title==target || s.Entry.Text.Trim()==target ||
                    (s.Start>=0 && (Range(s.Start,s.End)==target || s.Time(true).Replace(" – ","-")==target))).ToList();
                if(found.Count!=1) throw new FormatException(day.Date+" 未唯一匹配「"+target+"」，请用完整任务名或时段。");
                source=found[0]; old=source.Entry.Text;
            }
            string prefix=day.Date+"    ";
            if(call.name=="delete_task") {
                Remove(day,source);
                Changes.Add(prefix+"删除    "+old);
            } else if(call.name=="set_completed") {
                if(!source.HasTask) throw new FormatException("空闲时段没有可勾选的任务。");
                if(!call.completed.HasValue) throw new FormatException("缺少完成状态。");
                source.Entry.Done=call.completed.Value;
                Changes.Add(prefix+(source.Entry.Done?"完成    ":"取消完成    ")+old);
            } else if(call.name=="add_task" || call.name=="update_task" || call.name=="move_task") {
                if(call.name=="update_task" && string.IsNullOrWhiteSpace(call.title) && string.IsNullOrEmpty(call.start))
                    throw new FormatException("请说明修改后的标题或时间。");
                string title=Clean(string.IsNullOrWhiteSpace(call.title) && source!=null?source.Title:call.title);
                int start=source==null?-1:source.Start,end=source==null?-1:source.End;
                if(!string.IsNullOrEmpty(call.start) || !string.IsNullOrEmpty(call.end)) {
                    start=Minute(call.start,false); end=Minute(call.end,true);
                }
                bool done=source!=null && source.Completed;
                if(call.name=="update_task" && start==source.Start && end==source.End) {
                    if(start<0 && Slot.Parse(title).Start>=0) throw new FormatException("请把时间和标题分开。");
                    source.Entry.Text=(start<0?"":Range(start,end)+" ")+title;
                    Changes.Add(prefix+"修改    "+old+" → "+source.Entry.Text);
                    if(Focus==null) Focus=day;
                    return;
                }
                if(source!=null) Remove(day,source);
                if(call.name=="move_task") {
                    if(string.IsNullOrEmpty(call.to_date)) throw new FormatException("请说明要移到哪一天。");
                    day=Get(call.to_date);
                }
                string newText=Put(day,start,end,title,done);
                Changes.Add(prefix+(source==null?"新增    ":"修改    "+old+" → "+(call.name=="move_task"?day.Date+"  ":""))+newText);
            } else throw new FormatException("暂不支持该操作。");
            if(Focus==null) Focus=day;
        }
    }

    internal static class LocalRules {
        const string Num=@"[0-9零〇一二两三四五六七八九十]{1,3}";
        const string Period="早上|上午|中午|下午|晚上|凌晨";
        static readonly string Clock="(?<p>"+Period+")?\\s*(?<h>"+Num+@")\s*(?:(?:点|时)(?:钟)?(?:(?<half>半)|(?<m>"+Num+@")分?)?|[:：](?<m>\d{1,2}))?";
        static int Number(string s) {
            if(s=="") return 0;
            int n;
            if(int.TryParse(s,out n)) return n;
            s=s.Replace("两","二").Replace("〇","零");
            var parts=s.Split('十');
            if(parts.Length==2) return (parts[0]==""?1:Number(parts[0]))*10+Number(parts[1]);
            if(parts.Length>2) throw new FormatException("请核对数字。");
            n=0;
            foreach(char c in s) n=n*10+"零一二三四五六七八九".IndexOf(c);
            return n;
        }
        static string Time(Match m,string fallback) {
            string p=m.Groups["p"].Success?m.Groups["p"].Value:fallback;
            int h=Number(m.Groups["h"].Value),min=m.Groups["half"].Success?30:Number(m.Groups["m"].Value);
            if((p=="下午" || p=="晚上" || (p=="中午" && h<=6)) && h<12) h+=12;
            if(p=="凌晨" && h==12) h=0;
            if(h>23 || min>59) throw new FormatException("请核对时间。");
            return h.ToString("00")+":"+min.ToString("00");
        }
        public static List<PlanCall> Parse(string input,DateTime selected,DateTime now) {
            var calls=new List<PlanCall>();
            foreach(string raw in Regex.Split(input.Trim(),@"[\r\n；;。]+").Where(t=>!string.IsNullOrWhiteSpace(t))) {
                string text=Regex.Replace(raw.Trim(),@"^(请|帮我|安排|添加|新增|在)+","").Trim();
                // The Chinese Windows recognizer can emit mixed strings such as "明天3:00PM到四点".
                text=Regex.Replace(text,@"(\d{1,2}[:：]\d{2})\s*(AM|PM)",m=>
                    (m.Groups[2].Value.Equals("PM",StringComparison.OrdinalIgnoreCase)?"下午":"凌晨")+m.Groups[1].Value,RegexOptions.IgnoreCase);
                var day=Regex.Match(text,@"^(今天|明天|后天|\d{4}-\d{2}-\d{2})");
                string date=State.DateKey(selected);
                if(day.Success) {
                    date=day.Value.Length==10?day.Value:State.DateKey(now.Date.AddDays(day.Value=="明天"?1:day.Value=="后天"?2:0));
                    text=text.Substring(day.Length).Trim(' ','，',',');
                }
                var start=Regex.Match(text,"^"+Clock);
                if(!start.Success || (start.Value.All(char.IsDigit) && !Regex.IsMatch(text.Substring(start.Length),@"^\s*[-~到至—]")))
                    throw new FormatException("本地模式请按「明天下午三点到四点开会」输入，每行一项。复杂指令可配置模型。");
                string rest=text.Substring(start.Length).Trim();
                var end=Regex.Match(rest,@"^[-~到至—]\s*"+Clock);
                string a=Time(start,"");
                string b=end.Success?Time(end,start.Groups["p"].Value):DateTime.ParseExact(a,"HH:mm",CultureInfo.InvariantCulture).AddHours(1).ToString("HH:mm");
                string title=rest.Substring(end.Length).Trim(' ','，',',','。','！','.');
                if(title=="" || Regex.IsMatch(title,@"^[到至]|[，,].*(点|:\d\d)")) throw new FormatException("请检查任务和时间，多项安排请分行输入。");
                calls.Add(new PlanCall {name="add_task",date=date,start=a,end=b,title=title});
            }
            return calls;
        }
    }
}
