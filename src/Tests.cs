using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace ShiDian {
    class Tests {

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr handle,int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr key,IntPtr param);
        static int tests;
        static readonly string dir=Path.Combine(Path.GetTempPath(),"ShiDian-Tests");
        static void Assert(bool ok,string name) {
            if(!ok) throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name); tests++;
        }
        static void Render(Window w,string name) {
            w.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)w.Width,(int)w.Height,96,96,PixelFormats.Pbgra32);
            bmp.Render(w);
            var output=new PngBitmapEncoder();
            output.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(dir,name+".png"))) output.Save(stream);
        }
        static void Pump() {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        }
        static void Click(Button button) {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Reject(Action action,string label) {
            try { action(); } catch(FormatException) {Assert(true,label);return;}
            throw new Exception("Not rejected: "+label);
        }
        sealed class Mock : HttpMessageHandler {
            internal Func<HttpRequestMessage,string,int,HttpResponseMessage> Reply;
            int index;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
                var payload=message.Content==null?"":await message.Content.ReadAsStringAsync().ConfigureAwait(false);
                return Reply(message,payload,index++);
            }
        }
        static void TestModels() {
            var json=new JavaScriptSerializer();
            var date=new DateTime(2026,12,15);
            var args=new {date="2026-12-16",start="09:00",end="10:00",title="开会"};
            var fn=new {name="add_task",arguments=json.Serialize(args)};
            string plain=json.Serialize(new[]{fn});
            var cfg=new ModelSettings {Key="synthetic-test"};
            var handler=new Mock();
            handler.Reply=(message,text,i)=>{
                Assert(message.RequestUri.AbsoluteUri=="https://api.deepseek.com/chat/completions" &&
                       text.Contains("deepseek-flash") && text.Contains("add_task") && !text.Contains(cfg.Key)
                       && message.Headers.Authorization.Parameter==cfg.Key,"DeepSeek Flash endpoint and authentication");
                return new HttpResponseMessage {Content=new StringContent(json.Serialize(new {choices=new[]{new {message=new {tool_calls=new[]{new {function=fn}}}}}}))};
            };
            using(var http=new HttpClient(handler))
                Assert(ModelClient.Request(cfg,"开会",date,date,CancellationToken.None,http).GetAwaiter().GetResult().Single().title=="开会","DeepSeek tool reply");
            var encoded=cfg.Encode();
            Assert(!System.Text.Encoding.UTF8.GetString(encoded).Contains(cfg.Key) && ModelSettings.Decode(encoded).Key==cfg.Key,"encrypted settings round trip");
            var fallback=new Mock();
            fallback.Reply=(message,text,i)=>{
                if(i==0) return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest){Content=new StringContent("unsupported tools")};
                Assert(i==1 && !json.Deserialize<Dictionary<string,object>>(text).ContainsKey("tools"),"retry without tools once");
                return new HttpResponseMessage{Content=new StringContent(json.Serialize(new {choices=new[]{new {message=new {content=plain}}}}))};
            };
            using(var http=new HttpClient(fallback)) {
                Assert(ModelClient.Request(cfg,"测试",date,date,CancellationToken.None,http).GetAwaiter().GetResult().Single().title=="开会","JSON fallback");
            }
            Reject(()=>ModelClient.Read(json.Serialize(new {choices=new[]{new {message=new {tool_calls=new[]{new {function=new {name="unknown"}}}}}}})),"unknown tool rejected");
            Reject(()=>ModelClient.Read(json.Serialize(new {content=new[]{new {type="tool_use",name="set_completed",input=new {date="2026-12-15",target="开会",completed="false"}}}})),"bad boolean rejected");
            Reject(()=>new ModelSettings().Validate(),"missing key rejected");
        }
        static void TestFuture() {
            var state=new State();
            var now=new DateTime(2026,12,31,17,0,0);
            state.SelectDay(now);
            var active=state.Today;
            var next=now.Date.AddDays(1);
            var future=state.Preview(next);
            Assert(state.Days.Count==1 && future.Date=="2027-01-01","preview without persisting");
            var local=LocalRules.Parse("明天下午三点到四点开会。\n后天九点半散步",now,now);
            var draft=new Draft(state,now,local);
            Assert(draft.Changes.Count==2 && state.Days.Count==1 && !active.Text.Contains("开会"),"multiple drafts isolated");
            draft.Apply();
            Assert(state.Preview(next).Text.Contains("15-16 开会") && state.Preview(next.AddDays(1)).Text.Contains("9:30-10:30 散步"),"spoken times and dates");
            var tomorrow=state.Preview(next);
            Assert(tomorrow.Rows.Count==17 && tomorrow.Rows.Last().Text=="23-7:00 睡觉","fill empty template slot");
            var update=new PlanCall {name="update_task",date=tomorrow.Date,target="开会",title="周会"};
            var done=new PlanCall {name="set_completed",date=tomorrow.Date,target="周会",completed=true};
            var bad=new PlanCall {name="delete_task",date=tomorrow.Date,target="没有这项"};
            Reject(()=>new Draft(state,next,new[]{update,bad}),"reject partial batch");
            Assert(!tomorrow.Text.Contains("周会"),"rejection leaves no side effects");
            new Draft(state,next,new[]{update,done}).Apply();
            Assert(tomorrow.Slots().Single(s=>s.Title=="周会").Entry.Done,"edit and check");
            var conflict=new Draft(state,next,LocalRules.Parse("15-16 看书",next,now));
            Assert(conflict.Changes[0].Contains("重叠"),"overlap shown in preview");
            var store=new Store(Path.Combine(dir,"future"));
            store.Save(state);
            var loaded=store.Load();
            loaded.SelectDay(next.AddHours(3));
            Assert(loaded.Today.Date==active.Date,"future plan does not cut overnight short");
            loaded.SelectDay(next.AddHours(7));
            Assert(loaded.Today.Text==tomorrow.Text && loaded.Today.Rows.Any(r=>r.Done),"scheduled plan becomes active after restart");
            var move=new PlanCall {name="move_task",date=tomorrow.Date,to_date="2027-01-02",target="周会"};
            new Draft(state,next,new[]{move}).Apply();
            Assert(!tomorrow.Text.Contains("周会") && state.Preview(next.AddDays(1)).Text.Contains("周会"),"move task to another date");
            new Draft(state,next,new[]{new PlanCall{name="delete_task",date=move.to_date,target="周会"}}).Apply();
            Assert(!state.Preview(next.AddDays(1)).Text.Contains("周会"),"delete task");
            Reject(()=>new Draft(state,next,new[]{new PlanCall{name="add_task",date="2026-12-20",title="过去"}}),"past dates rejected");
        }
        static void TestSpeech() {
            using(var verify=new HttpClient(new Mock {Reply=(msg,payload,i)=>{
                Assert(msg.Method==HttpMethod.Get && msg.RequestUri.AbsoluteUri=="https://api.deepseek.com/user/balance","verify API first");
                return new HttpResponseMessage {Content=new StringContent("{\"is_available\":true}")};
            }})) ModelClient.Verify(new ModelSettings {Key="fake"},CancellationToken.None,verify).GetAwaiter().GetResult();
            using(var noBalance=new HttpClient(new Mock {Reply=(msg,payload,i)=>new HttpResponseMessage {Content=new StringContent("{\"is_available\":false}")}}))
                Reject(()=>ModelClient.Verify(new ModelSettings {Key="fake"},CancellationToken.None,noBalance).GetAwaiter().GetResult(),"insufficient balance");
            using(var invalid=new HttpClient(new Mock {Reply=(msg,payload,i)=>new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)})) {
                bool denied=false;
                try {ModelClient.Verify(new ModelSettings {Key="fake"},CancellationToken.None,invalid).GetAwaiter().GetResult();}
                catch(UnauthorizedAccessException) {denied=true;}
                Assert(denied,"invalid key rejected");
            }
            var pcm=new byte[32000];
            var wave=Microphone.Wave(pcm);
            Assert(wave.Length==32044 && BitConverter.ToInt32(wave,24)==16000 && BitConverter.ToInt16(wave,22)==1 &&
                BitConverter.ToInt16(wave,34)==16 && BitConverter.ToInt32(wave,40)==pcm.Length,"mono PCM WAV format");
            Reject(()=>Microphone.Wave(new byte[4]),"too short");
            var handler=new Mock();
            handler.Reply=(message,text,i)=>{
                var file=((MultipartFormDataContent)message.Content).Single();
                Assert(message.RequestUri.AbsoluteUri=="https://api.deepseek.com/v1/tools/asr" &&
                    file.Headers.ContentDisposition.Name.Trim('"')=="file" && message.Headers.Authorization.Parameter=="unit-test" &&
                    file.ReadAsByteArrayAsync().Result.SequenceEqual(wave),"DeepSeek multipart voice upload");
                return new HttpResponseMessage {Content=new StringContent("{\"text\":\"明天下午三点到四点开会\"}")};
            };
            using(var http=new HttpClient(handler)) {
                var result=ModelClient.Transcribe(new ModelSettings{Key="unit-test"},wave,CancellationToken.None,http).GetAwaiter().GetResult();
                var now=DateTime.Now;
                var state=new State();state.SelectDay(now);
                var draft=new Draft(state,now,LocalRules.Parse(result,now,now));
                Assert(draft.Focus.Date==State.DateKey(now.AddDays(1)) && draft.Focus.Text.Contains("15-16 开会"),"ASR response to dated draft");
            }
        }
        static void TestData() {
            var state=new State();
            DateTime now=new DateTime(2026,12,15,21,35,0);
            state.SelectDay(now);
            Day today=state.Today;
            Assert(today.Rows.Count==17 && today.Rows[16].Text=="23-7:00 睡觉","starter rows");
            Assert(Enumerable.Range(0,1440).All(m=>today.Slots().Count(s=>s.Active(now.Date.AddMinutes(m)))==1),"every minute covered once");
            Assert(Slot.Parse("08：30 ～ 9:05 写作").Active(now.Date.AddHours(9)),"minute format");
            Assert(Slot.Parse("12:00-13:00").Active(now.Date.AddHours(13))==false,"end exclusive");
            Assert(Slot.Parse("23-24 总结").End==1440 && Slot.Parse("文字任务").Start==-1,"midnight and untimed");
            var samples=new State();
            Assert(samples.AllPlans().Count()==3 && samples.Plans.Count==0,"three built-ins separate from personal plans");
            foreach(var plan in State.SystemPlans) {
                samples.SetDefault(plan);
                var slots=samples.Preview(now).Slots();
                Assert(Enumerable.Range(0,1440).All(m=>slots.Count(t=>t.Active(now.Date.AddMinutes(m)))==1),"full day "+plan.Name);
            }
            var custom=new Plan("标准作息","跑步");
            samples.Plans.Add(custom);
            samples.Plans.Add(new Plan("周末","读书"));
            samples.DefaultName=custom.Name;samples.SystemDefault=false;
            Assert(samples.AllPlans().First()==custom && samples.DefaultPlan()==custom,"legacy user name takes priority");
            samples.SetDefault(State.SystemPlans[1]);
            Assert(samples.DefaultPlan()!=custom,"system selection independent of same-name custom plan");
            samples.SetDefault(custom);samples.RemovePlan(custom);
            Assert(samples.DefaultPlan()==samples.Plans[0],"fallback to another personal plan");
            var example=new Day();
            example.Update("7-8\r\n8-9  早餐\r\n9-10   \r\n取快递\r\n",false);
            example.Rows[0].Done=example.Rows[1].Done=true;
            Assert(example.Slots().Count(t=>t.HasTask)==2 && example.Slots().Count(t=>t.Completed)==1,"ignore checked empty ranges, count untimed tasks");
            example.Update("7-8 晨跑\r\n8-9",true);
            Assert(!example.Rows.Any(r=>r.Done),"no stale completion entering or leaving empty slots");
            today.Update(today.Text.Replace("8-9","8-9 早餐"),true);
            today.Rows[1].Done=true;
            today.Update("备忘\r\n"+today.Text,true);
            Assert(today.Rows[2].Done && today.Rows.Count==18,"preserve completion");
            state.Plans.Add(new Plan("周末","9-11 早餐\r\n11-14 编程"));
            state.DefaultName="周末";
            state.SelectDay(now.Date.AddHours(30.999));
            Assert(today==state.Today,"sleep across midnight");
            today.Update("23-7",true);
            today.Update("23-",true);
            state.SelectDay(now.Date.AddHours(30.9995));
            Assert(today==state.Today,"editing overnight row does not reset the day");
            today.Update(State.Initial.Replace("9-10","9-10 开会"),false);
            today.Rows[2].Done=true;
            state.SelectDay(now.Date.AddHours(31));
            Assert(today!=state.Today && state.Today.Rows.Count==2 && !state.Today.Rows.Any(t=>t.Done),"daily reset uses template");
            var store=new Store(dir);
            store.Save(state);
            state.Compact=true;
            store.Save(state);
            var loaded=store.Load();
            loaded.SelectDay(now.Date.AddHours(32));
            Assert(loaded.Compact && loaded.Today.Text==state.Today.Text && loaded.Days[0].Rows[2].Done,"persistence");
            var backup=Path.Combine(dir,"test-backup.xml");
            store.Export(state,backup);
            var copy=store.ReadBackup(backup);
            Assert(copy.Days.Count==2 && !copy.Compact && copy.DefaultPlan().Name=="周末","backup contains schedules without display preferences");
            var restored=new State {ShortcutKeys="Off",Opacity=39};
            restored.SelectDay(now);
            var alternate=new Store(Path.Combine(dir,"restore"));
            alternate.Save(restored);
            alternate.Restore(restored,copy,now.Date.AddHours(32));
            Assert(restored.Opacity==39 && restored.ShortcutKeys=="Off" && restored.Days.Count==2 &&
                Directory.GetFiles(alternate.Folder,"before-import-*.xml").Length>0,"restore keeps local settings and safety copy");
            File.WriteAllText(backup,"<State/>");
            bool invalid=false;
            try {store.ReadBackup(backup);} catch(InvalidDataException) {invalid=true;}
            Assert(invalid,"empty backup rejected");
            File.WriteAllText(Path.Combine(dir,"state.xml"),"broken");
            Assert(store.Load().Days.Count==2,"backup recovery");
        }
        static void TestWindows() {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var state=new State();
            var now=DateTime.Now;
            state.SelectDay(now);
            var o=new Overlay(state);
            o.Render(now);
            var under=new Window();
            under.Width=o.Width; under.Height=o.Height; under.WindowStyle=WindowStyle.None; under.ResizeMode=ResizeMode.NoResize;
            under.Background=Ui.Brush("#203C55");
            under.Left=o.Left; under.Top=o.Top; under.ShowActivated=false; under.ShowInTaskbar=false;
            under.Topmost=true; under.Show(); Pump(); System.Threading.Thread.Sleep(120); Pump();
            var spot=under.PointToScreen(new Point(45,44));
            IntPtr before=Native.WindowFromPoint(new System.Drawing.Point((int)spot.X,(int)spot.Y));
            o.Show();
            Pump();
            Render(o,"default");
            var pt=o.PointToScreen(new Point(45,44));
            var hit=Native.WindowFromPoint(new System.Drawing.Point((int)pt.X,(int)pt.Y));
            if(before==new WindowInteropHelper(under).Handle) Assert(before==hit,"pointer passes to underlying window");
            else Console.WriteLine("SKIP physical hit check: reference window obscured");
            Assert((GetWindowLong(new WindowInteropHelper(o).Handle,-20)&0x08080020)==0x08080020,
                "layered, transparent to clicks and non-activating");
            under.Close();
            state.Today.Update(State.Initial.Replace("7-8","7-8 晨跑").Replace("8-9","8-9 吃早餐").Replace("9-10","9-10 回顾项目进度").Replace("20-21","20-21 读书"),false);
            state.Today.Rows[0].Done=true; state.Today.Rows[1].Done=true;
            o.Render(now); Pump(); Render(o,"large");
            state.Compact=true;
            o.Render(now); Pump(); Render(o,"small");
            o.HoverAt(now,new Point(16,16)); Pump();
            var bubble=app.Windows.OfType<Glass>().Single(w=>w!=o);
            Assert(bubble.IsVisible && ((StackPanel)((Border)bubble.Content).Child).Children.OfType<TextBlock>().Last().Text=="晨跑",
                "dot hover shows matching task");
            Render(bubble,"tip");
            o.HoverAt(now,new Point(-10,30));
            Assert(!bubble.IsVisible,"hint closes when pointer leaves");
            var originalDay=state.Today;
            var mixed=new Day {Date=originalDay.Date};
            mixed.Update("取快递\r\n9-10 开会\r\n下午整理资料\r\n10-12 写代码\r\n25-26 待确认\r\n12-13 午餐",false);
            int divider;
            var grouped=Overlay.Group(mixed.Slots(),now,8,out divider);
            Assert(divider==3 && grouped.Select(r=>r.Index).SequenceEqual(new[]{1,3,5,0,2,4}),"stable partition with invalid time");
            var limited=Overlay.Group(mixed.Slots(),now.Date.AddHours(12),2,out divider);
            Assert(divider==1 && limited[0].Title=="午餐" && limited[1].Title=="取快递","limited space shows both sections");
            Overlay.Group(grouped.Skip(3).ToList(),now,4,out divider);
            Assert(divider==0,"no rule for one group");
            state.Today=mixed;state.Compact=false;
            o.Render(now.Date.AddHours(10));Pump();Render(o,"groups");
            state.Compact=true;o.Render(now);Pump();
            o.HoverAt(now,new Point(16,72));Pump();
            Assert(!bubble.IsVisible,"separator has no hover target");
            o.HoverAt(now,new Point(16,89));Pump();
            Assert(bubble.IsVisible && ((StackPanel)((Border)bubble.Content).Child).Children.OfType<TextBlock>().Last().Text=="取快递","untimed hover matches");
            state.Today=originalDay;
            o.Dismiss();
            bool guideStarted=false;
            var guide=Dialogs.Guide("Alt+Q",()=>guideStarted=true);
            guide.Show();Pump();Render(guide,"guide");
            var guidePanel=(Grid)((Border)guide.Content).Child;
            Assert(guidePanel.Children.OfType<Border>().Count(b=>b.Child is TextBlock)==3,"three onboarding steps");
            Click(guidePanel.Children.OfType<Button>().Single(b=>b.IsDefault));
            Assert(guideStarted && !guide.IsVisible,"guide editor action");
            state.Compact=false;
            var editor=new Editor(state,()=>{},()=>{});
            editor.SetShortcuts("Alt+Q","Alt+W","Alt+E");
            editor.VoiceShortcut("Alt+V");
            editor.Open(); editor.Tick(); Pump(); Render(editor,"editor");
            var panel=(Grid)((Viewbox)((Border)editor.Content).Child).Child;
            var text=panel.Children.OfType<Border>().Select(x=>x.Child).OfType<Grid>().SelectMany(x=>x.Children.OfType<TextBox>()).Single();
            Console.WriteLine("Editor scroll "+text.ExtentHeight+" / "+text.ViewportHeight+", Y="+text.VerticalOffset);
            Assert(text.ExtentHeight<=text.ViewportHeight+1,"17 rows fit editor");
            Assert(panel.Children.OfType<TextBlock>().Any(t=>t.Text=="2 / 5  已完成"),"progress excludes placeholders");
            var original=state.Today.Text;
            var originalCount=state.Days.Count;
            Click(panel.Children.OfType<Button>().Single(b=>b.Content.ToString()=="›")); Pump();
            Assert(editor.Selected!=state.Today && state.Days.Count==originalCount,"navigate without saving");
            text.Text=text.Text.Replace("9-10","9-10 计划评审"); Pump();
            Assert(state.Today.Text==original && state.Days.Count==originalCount+1,"future edit isolated");
            Render(editor,"future");
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var cal=app.Windows.OfType<Window>().Single(w=>w.Title=="选择日期");
                Render(cal,"calendar");
                var p=(Grid)((Border)cal.Content).Child;
                Click(p.Children.OfType<Button>().Single(b=>b.Content.ToString()=="回到今天"));
            }));
            Click(panel.Children.OfType<Button>().Single(b=>b.ToolTip as string=="打开日历")); Pump();
            Assert(editor.Selected==state.Today && text.Text==original && !text.CanUndo,"calendar returns today without stale undo");
            var help=panel.Children.OfType<Border>().Single(b=>b.ToolTip is ToolTip);
            editor.VoiceShortcut("Ctrl+F6");
            var tips=(StackPanel)((ToolTip)help.ToolTip).Content;
            Assert(tips.Children.OfType<TextBlock>().Count(t=>t.Text.Contains("Ctrl+F6"))==2,"both recording modes use custom shortcut");
            editor.VoiceShortcut("Alt+V");
            var tip=(ToolTip)help.ToolTip;
            tip.PlacementTarget=help;
            tip.IsOpen=true; Pump();
            Assert(tip.IsVisible && tip.ActualHeight>60,"voice help popup renders");
            tip.IsOpen=false;
            var yesterday=state.Today.CalendarDate.AddDays(-1);
            var past=state.Preview(yesterday);
            past.Update("7-8 晨跑\r\n8-9 早餐\r\n9-10 整理会议记录\r\n10-11 项目讨论\r\n11-12 写周报",false);
            past.Rows[0].Done=past.Rows[1].Done=past.Rows[3].Done=true;
            state.Commit(past);
            Click(panel.Children.OfType<Button>().Single(b=>b.Content.ToString()=="‹")); Pump();
            Assert(editor.Selected==past && text.IsReadOnly && text.Text==past.Text && past.Rows[0].Done,"yesterday is read-only with completion");
            Assert(panel.Children.OfType<Button>().Count(b=>!b.IsEnabled && (b.Content.ToString().Contains("模板") || b.Content.ToString().Contains("语音待办")))==3,"history blocks voice and templates");
            Render(editor,"history");
            var savedCount=state.Days.Count;
            editor.Navigate(yesterday.AddDays(-1));Pump();
            Assert(text.IsReadOnly && text.Text=="" && state.Days.Count==savedCount,"no fake history or writes");
            editor.Navigate(yesterday.AddMonths(1));
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var cal=app.Windows.OfType<Window>().Single(w=>w.Title=="选择日期");
                var root=(Grid)((Border)cal.Content).Child;
                var back=root.Children.OfType<Button>().Single(b=>b.Content.ToString()=="‹");
                Assert(back.IsEnabled,"calendar can go back a month");
                Click(back); Pump();Render(cal,"calendar");
                var day=root.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<Button>()).Single(b=>b.Content.ToString()==yesterday.Day.ToString());
                Assert(day.IsEnabled,"calendar allows yesterday");
                Click(day);
            }));
            Click(panel.Children.OfType<Button>().Single(b=>b.ToolTip as string=="打开日历"));Pump();
            Assert(editor.Selected==past && text.IsReadOnly,"calendar opens history");
            Click(panel.Children.OfType<Button>().Single(b=>b.Content.ToString()=="今天"));Pump();
            Assert(!text.IsReadOnly && editor.Selected==state.Today && !text.CanUndo,"today restores editing");
            Render(editor,"editor");
            var draft=new Draft(state,now,LocalRules.Parse("后天下午四点到五点讨论",now,now));
            editor.Review("后天下午四点到五点讨论",draft);
            Pump();Render(editor,"voice");
            Assert(editor.Busy && state.Today.Text==original,"inline preview without mutation");
            editor.CancelVoice();
            Assert(!editor.Busy && state.Today.Text==original,"cancel inline preview");
            editor.Review("后天下午四点到五点讨论",draft);
            Click(panel.Children.OfType<Border>().Select(b=>b.Child).OfType<Grid>().SelectMany(g=>g.Children.OfType<Button>()).Single(b=>b.Content.ToString()=="确认应用"));
            Assert(editor.Selected.Text.Contains("16-17 讨论") && state.Today.Text==original,"apply and navigate to voice target");
            Click(panel.Children.OfType<Button>().Single(b=>b.Content.ToString()=="今天")); Pump();
            using(var voice=new VoiceSession(editor,state,()=>{})) {
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=app.Windows.OfType<Window>().Single(w=>w.Title=="DeepSeek 语音设置");
                    Render(dialog,"settings");dialog.Close();
                }));
                voice.Configure();
            }
            Assert(!editor.Busy,"settings release editor");
            Assert(!VoiceSession.IsHold(349) && VoiceSession.IsHold(350),"press threshold");

            var slider=panel.Children.OfType<Slider>().Single();
            slider.Value=45;
            Assert(state.Opacity==45,"opacity control");
            var switchDisplay=panel.Children.OfType<Button>().Single(b=>b.Content.ToString().StartsWith("显示器"));
            if(System.Windows.Forms.Screen.AllScreens.Length>1) {
                var initial=Ui.Screen(state);
                Click(switchDisplay);
                Assert(Ui.Screen(state).DeviceName!=initial.DeviceName,"display selector");
                o.Render(now);
                var right=(o.Left+o.Width+20)*Ui.Scale(o);
                Assert(Math.Abs(right-Ui.Screen(state).WorkingArea.Right)<2,"overlay aligned on second monitor");
            }
            text.AppendText("\r\n新任务");
            text.ScrollToEnd(); Pump();
            Assert(state.Today.Rows.Count==18 && text.VerticalOffset>0,"editor scroll");
            var gutter=((Grid)text.Parent).Children.OfType<Canvas>().Last();
            Click(gutter.Children.OfType<Button>().Last());
            Assert(state.Today.Rows.Last().Done,"click checkbox");
            foreach(string key in new[]{"存为模板","选择模板"}) {
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=app.Windows.OfType<Window>().Single(w=>w.Title==key);
                    Render(dialog,key=="存为模板"?"save":"choose");
                    if(key=="存为模板") {
                        var dialogPanel=(Grid)((Border)dialog.Content).Child;
                        Click(dialogPanel.Children.OfType<Button>().Single(b=>b.IsDefault));
                    } else {
                        var root=(Grid)((Border)dialog.Content).Child;
                        var list=root.Children.OfType<ListBox>().Single();
                        Assert(list.Items.Count==4 && list.SelectedIndex==0,"personal template selected first");
                        list.SelectedIndex=2;
                        Assert(!root.Children.OfType<Button>().Single(b=>b.Content.ToString()=="删除").IsEnabled,"system template protected");
                        dialog.Close();
                    }
                }));
                Click(panel.Children.OfType<Button>().Single(b=>b.Content.ToString()==key));
                Assert(!editor.Busy && state.Plans.Count==1,key=="存为模板"?"template save dialog":"template selection dialog");
            }
            editor.Quitting=true; editor.Close();
            o.Finish();
            int[] accepted=null;
            var riskDialog=new Hotkeys(null,Hotkeys.Preset("QWE"),v=>{accepted=v;return null;},v=>v==0x675);
            riskDialog.Show();Pump();
            var riskGrid=(Grid)((Border)riskDialog.Content).Child;
            var riskButtons=riskGrid.Children.OfType<Button>().ToList();
            var field=riskButtons.Single(b=>b.Content.ToString()=="Alt+V");
            var confirm=riskGrid.Children.OfType<CheckBox>().Single();
            var submit=riskButtons.Single(b=>b.Content.ToString()=="保存并启用");
            Click(field);Pump();Render(riskDialog,"hotkeys");riskDialog.Capture(Key.F6,ModifierKeys.Control|ModifierKeys.Shift);
            Assert(!submit.IsEnabled && field.ToolTip.ToString().Contains("占用"),"occupied shortcut explains block");
            Click(field);riskDialog.Capture(Key.V,ModifierKeys.Shift);Pump();
            Assert(!submit.IsEnabled && confirm.IsVisible && field.ToolTip.ToString().Contains("大写字母 V"),"shift letter requires confirmation");
            Render(riskDialog,"risk");
            confirm.IsChecked=true;confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(submit.IsEnabled,"explicit consent enables save");
            Click(field);riskDialog.Capture(Key.D2,ModifierKeys.Shift);
            Assert(!submit.IsEnabled && field.ToolTip.ToString().Contains("符号"),"changed digit requires fresh consent");
            confirm.IsChecked=true;confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(submit);
            Assert(accepted!=null && accepted[3]==0x432,"confirmed shift digit committed");
            Assert(Hotkeys.Risk(0x243).Contains("复制") && Hotkeys.Risk(0x475)==null,"common editing shortcuts warn but Shift+F6 does not");
            var reopened=new Hotkeys(null,accepted,v=>null,v=>false);
            Assert(((Grid)((Border)reopened.Content).Child).Children.OfType<Button>().Any(b=>b.Content.ToString().Contains("有风险")),"saved warning persists");
            reopened.Close();
            var controlStore=new Store(Path.Combine(dir,"controller"));
            var demo=new State();
            demo.SelectDay(now);
            demo.Today.Update("0-24 工作",false);
            controlStore.Save(demo);
            var keyPath=@"Software\ShiDianTodoTest-"+Guid.NewGuid().ToString("N");
            var exe=Path.Combine(dir,"测试 目录","时点.exe");
            var startup=new Startup(exe,keyPath);
            try {
            using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset))
            using(var controller=new Controller(controlStore,signal,startup,true)) {
                Pump();
                var overlay=app.Windows.OfType<Overlay>().Single();
                var handle=new WindowInteropHelper(overlay).Handle;
                var tray=(System.Windows.Forms.NotifyIcon)typeof(Controller).GetField("tray",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(controller);
                Console.WriteLine("Registered shortcuts: "+string.Join(", ",tray.ContextMenuStrip.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Select(m=>m.ShortcutKeyDisplayString).Where(t=>!string.IsNullOrEmpty(t))));
                Action<int> command=id=>{SendMessage(handle,0x312,(IntPtr)id,IntPtr.Zero);Pump();};
                Assert(overlay.IsVisible && overlay.Width>100,"starts in large view");
                Program.NotifyExisting(signal,true);
                Assert(!signal.WaitOne(0),"duplicate automatic launch stays silent");
                Program.NotifyExisting(signal,false);
                Assert(signal.WaitOne(0),"manual second launch requests editor");
                var items=tray.ContextMenuStrip.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToList();
                var launch=items.Single(item=>item.Text=="开机自动启动");
                Assert(!launch.Checked && !startup.Registered && tray.ContextMenuStrip.ShowCheckMargin,"startup off by default");
                launch.PerformClick(); Pump();
                Assert(launch.Checked && startup.Registered,"tray registers startup");
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath)) {
                    Assert((string)key.GetValue("ShiDianTodo")=="\""+exe+"\" --startup","quoted startup path");
                }
                var moved=new Startup(typeof(Tests).Assembly.Location,keyPath);
                moved.Repair();
                startup.Repair();
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath)) {
                    Assert(((string)key.GetValue("ShiDianTodo")).Contains(typeof(Tests).Assembly.Location),"repair moved executable and preserve existing path");
                }
                launch.PerformClick();Pump();
                startup.Repair();
                Assert(!launch.Checked && !startup.Registered,"disabled startup stays off");
                var layouts=items.Single(item=>item.Text=="全局快捷键").DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().ToList();
                Func<string,bool> matches=keys=>Enumerable.Range(0,3).All(i=>{
                    string label=items[i].ShortcutKeyDisplayString;
                    return string.IsNullOrEmpty(label) || label=="Alt+"+keys[i];
                });
                Assert(layouts[0].Checked && matches("QWE"),"default letter shortcuts");
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=app.Windows.OfType<Hotkeys>().Single();
                    var controls=((Grid)((Border)dialog.Content).Child).Children.OfType<Button>().ToArray();
                    Click(controls.Single(b=>b.Content.ToString().StartsWith("Alt+Q")));
                    dialog.Capture(Key.F6,ModifierKeys.Control);
                    Click(controls.Single(b=>b.Content.ToString()=="取消"));
                }));
                layouts[3].PerformClick();Pump();
                Assert(layouts[0].Checked && matches("QWE") && controlStore.Load().CustomKeys==null,"cancel restores original shortcuts");
                layouts[1].PerformClick(); Pump();
                Assert(layouts[1].Checked && matches("123") && controlStore.Load().ShortcutKeys=="123","number shortcuts saved");
                layouts[2].PerformClick(); Pump();
                Assert(items.Take(3).All(i=>string.IsNullOrEmpty(i.ShortcutKeyDisplayString)) && controlStore.Load().ShortcutKeys=="Off","disable global keys");
                Assert(!Hotkeys.Valid(new[]{337,337,0,0}) && Hotkeys.Valid(new[]{0x441,0,0,0}),"duplicate rejected and shift typing allowed");
                Assert(Hotkeys.Valid(new[]{0x351,0,0,0x675}) && Hotkeys.Label(0x675)=="Ctrl+Shift+F6","custom key labels");
                Assert(Hotkeys.Held(117,6,k=>k==117||k==16||k==17) && !Hotkeys.Held(117,6,k=>k==117||k==17),"voice respects chosen modifiers");
                var reserved=new[]{0x77a,0,0,0};
                if(Hotkeys.Register(handle,62,reserved[0])) {
                    try { Assert(Hotkeys.Conflict(handle,reserved,new int[4])==0,"system registration conflict detected"); }
                    finally { Native.UnregisterHotKey(handle,62); }
                }
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dialog=app.Windows.OfType<Hotkeys>().Single();
                    var controls=((Grid)((Border)dialog.Content).Child).Children.OfType<Button>().ToArray();
                    Click(controls.Single(b=>b.Content.ToString()=="恢复默认")); Pump();
                    var voiceField=controls.Single(b=>b.Content.ToString().StartsWith("Alt+V"));
                    var previousLabel=voiceField.Content.ToString();
                    var apply=controls.Single(b=>b.Content.ToString()=="保存并启用");
                    Click(voiceField);Pump();

                    dialog.Capture(Key.LeftCtrl,ModifierKeys.Control);
                    Assert(voiceField.Content.ToString()=="Ctrl+…" && !apply.IsEnabled,"modifier preview");
                    dialog.Capture(Key.F4,ModifierKeys.Alt);
                    Assert(!apply.IsEnabled && dialog.IsVisible,"reject reserved Alt+F4");
                    dialog.Capture(Key.A,ModifierKeys.None);
                    Assert(!apply.IsEnabled,"reject unmodified typing");
                    var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(dialog),0,Key.Escape) {
                        RoutedEvent=Keyboard.PreviewKeyDownEvent
                    };
                    voiceField.RaiseEvent(escape);
                    Assert(voiceField.Content.ToString()==previousLabel && dialog.IsVisible,"escape cancels current capture");
                    Click(voiceField);
                    dialog.Capture(Key.Q,ModifierKeys.Alt);
                    Assert(!apply.IsEnabled && voiceField.Content.ToString().Contains("不可用"),"duplicate blocks saving");
                    Click(voiceField);
                    dialog.Capture(Key.F6,ModifierKeys.Control|ModifierKeys.Shift);
                    Assert(voiceField.Content.ToString().StartsWith("Ctrl+Shift+F6"),"record function key");
                    Click(voiceField);
                    dialog.Capture(Key.D2,ModifierKeys.Alt);
                    Assert(voiceField.Content.ToString().StartsWith("Alt+2"),"record number key");
                    foreach(var b in controls.Where(b=>b.Content.ToString()=="停用")) Click(b);
                    Click(voiceField);
                    dialog.Capture(Key.V,ModifierKeys.Control|ModifierKeys.Shift|ModifierKeys.Alt);
                    Click(controls.Single(b=>b.Content.ToString()=="保存并启用"));
                    if(dialog.IsVisible) dialog.Close();
                }));
                layouts[3].PerformClick();Pump();
                Assert(layouts[3].Checked && controlStore.Load().CustomKeys.SequenceEqual(new[]{0,0,0,0x756}),"custom shortcut live and persisted");
                layouts[2].PerformClick(); Pump();
                Assert(controlStore.Load().CustomKeys[3]==0x756,"custom layout survives preset change");
                var mouseClick=tray.GetType().GetMethod("OnMouseClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                mouseClick.Invoke(tray,new object[]{new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left,1,0,0,0)});
                Pump();
                var activeEditor=app.Windows.OfType<Editor>().Single();
                Assert(activeEditor.IsVisible && !overlay.IsVisible,"one tray click opens editor with shortcuts off");
                bool held=Native.RegisterHotKey(handle,10,0x4001,'Q');
                try {
                    layouts[0].PerformClick(); Pump();
                    Assert(string.IsNullOrEmpty(items[0].ShortcutKeyDisplayString) && matches("QWE"),"busy key falls back to tray");
                } finally { if(held) Native.UnregisterHotKey(handle,10); }
                layouts[0].PerformClick(); Pump();
                Assert(!held || items[0].ShortcutKeyDisplayString=="Alt+Q","re-register released shortcut");
                items[0].PerformClick(); Pump();
                Assert(overlay.IsVisible,"tray locks editor");
                command(2);
                Assert(controlStore.Load().Days.Last().Rows.Count(r=>r.Done)==1,"mark current by shortcut message");
                command(3);
                Assert(overlay.Width==32,"switch to dots");
                command(1);
                Assert(!overlay.IsVisible && app.Windows.OfType<Editor>().Single().IsVisible,"unlock");
                command(1);
                Assert(overlay.IsVisible && controlStore.Load().Compact,"lock and save");
            }
            } finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(keyPath,false); }
            app.Shutdown();
        }
        [STAThread] public static int Main() {
            try {
                Directory.CreateDirectory(dir);
                TestData();
                TestFuture();
                TestModels();
                TestSpeech();
                TestWindows();
                Console.WriteLine(tests+" tests passed. "+dir);
                return 0;
            } catch(Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
