using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace ShiDian {
    class Editor : Window {
        readonly State state;
        readonly Action save, finish;
        readonly TextBox input;
        readonly Canvas gutter=new Canvas {ClipToBounds=true};
        readonly Canvas highlights=new Canvas {ClipToBounds=true, IsHitTestVisible=false};
        readonly Button large, small, screen;
        readonly TextBlock opacityLabel, template, heading, count, status;
        readonly Button date,previous,next,today;
        public Day Selected {get;private set;}
        readonly TextBlock editShortcut, doneShortcut, modeShortcut;
        readonly Border progress;
        readonly Grid surface;
        bool loading;
        string notice;
        DateTime noticeEnd;
        const int LineHeight=26;
        public bool Busy;
        internal Action StartVoice, CustomizeKeys;
        internal Action CancelVoice;
        internal readonly Grid panel;
        readonly Button voice, chooseTemplate, saveTemplate;
        readonly Border voiceHelp;
        readonly TextBlock emptyHistory;
        internal bool IsHistory { get { return Selected!=null && Selected.CalendarDate<state.Today.CalendarDate; } }
        internal void VoiceShortcut(string key) {
            key=key??"";
            var help=new StackPanel();
            help.Children.Add(Ui.Label("语音待办",14,Ui.Mint,true));
            help.Children.Add(Ui.Label(key==""?"长按录音需先在「自定义快捷键」中设置语音键":
                "长按 "+key+" 至少 0.35 秒，松开任一键发送。",13,Ui.White));
            help.Children.Add(Ui.Label((key==""?"点击「语音待办」":"轻按 "+key+" 或点击「语音待办」")+"，再单击任意位置发送。",13,Ui.White));
            help.Children.Add(Ui.Label("看到录音提示后再说话。Esc 放弃录音，发送后需确认才写入。",12,Ui.Muted));
            foreach(TextBlock line in help.Children) line.Margin=new Thickness(0,3,0,3);
            voiceHelp.ToolTip=new ToolTip {Content=help,Background=Ui.Brush(Ui.Dark),BorderBrush=Ui.Brush(Ui.Edge),Padding=new Thickness(14,9,14,9)};
            voice.Content=string.IsNullOrEmpty(key)?"语音待办":"语音待办   "+key;
            voice.Width=Math.Max(122,Math.Min(250,80+key.Length*8));
            voice.Margin=new Thickness(625-voice.Width,17,0,0);
        }
        public Editor(State data, Action changed, Action locked) {
            state=data; save=changed; finish=locked;
            Ui.Shell(this,726,660);
            Title="时点 · 编辑今日待办";
            var frame=Ui.Panel(Ui.Dark,18,0,"#394353");
            panel=new Grid {Width=724, Height=658};
            frame.Child=new Viewbox { Child=panel, Stretch=Stretch.Uniform };
            Content=frame;
            var brand=Ui.At(panel,new Grid(),24,22,28,28);
            Ui.Center(brand,new Ellipse {Width=24,Height=24,Stroke=Ui.Brush(Ui.Mint),StrokeThickness=2.5});
            Ui.Center(brand,Ui.Dot(Ui.Mint,7));
            Ui.At(brand,new Border {CornerRadius=new CornerRadius(5),Background=Ui.Brush(Ui.Mint),
                BorderBrush=Ui.Brush(Ui.Dark),BorderThickness=new Thickness(2)},17,0,11,11);
            Ui.At(panel,Ui.Label("时点",18,Ui.White,true),61,22);
            Ui.At(panel,Ui.Label(" / ",16,Ui.Dim),111,23);
            heading=Ui.At(panel,Ui.Label("今日待办",15,Ui.Muted),137,25);
            Ui.Drag(this,panel,517);
            voice=Ui.At(panel,Ui.Button("语音待办",()=>{ if(!Busy && StartVoice!=null) StartVoice(); }),534,17,122,35);
            voiceHelp=Ui.At(panel,Ui.Panel(Ui.Surface,11,0,Ui.Edge),635,23,22,22);
            var mark=Ui.Label("?",14,Ui.Mint,true);
            mark.TextAlignment=TextAlignment.Center;
            voiceHelp.Child=mark;
            voiceHelp.Cursor=Cursors.Help;
            ToolTipService.SetInitialShowDelay(voiceHelp,180);
            ToolTipService.SetShowDuration(voiceHelp,30000);
            VoiceShortcut("");
            voice.Foreground=Ui.Brush(Ui.Mint);
            voice.ToolTip="点击开始录音，再点任意位置结束。快捷键也可长按，松手结束。Esc 取消。";
            Ui.At(panel,Ui.CloseButton(CloseAndLock),672,17,34,34).ToolTip="保存并锁定  Esc";
            Ui.At(panel,Ui.Panel(Ui.Edge,0),0,69,724,1);

            previous=Ui.At(panel,Ui.Button("‹",()=>Navigate(Selected.CalendarDate.AddDays(-1))),24,83,30,33);
            date=Ui.At(panel,Ui.Button("",PickDate),59,83,159,33);
            date.ToolTip="打开日历";
            date.FontWeight=FontWeights.SemiBold;
            next=Ui.At(panel,Ui.Button("›",()=>Navigate(Selected.CalendarDate.AddDays(1))),223,83,30,33);
            previous.FontSize=next.FontSize=19;
            previous.ToolTip="前一天"; next.ToolTip="后一天";
            today=Ui.At(panel,Ui.Button("今天",()=>Navigate(state.Today.CalendarDate)),259,83,51,33);
            today.Foreground=Ui.Brush(Ui.Mint);
            count=Ui.At(panel,Ui.Label("",13,Ui.Mint),312,91,116);
            count.TextAlignment=TextAlignment.Right;
            Ui.At(panel,Ui.Panel(Ui.Edge,2),26,124,401,4);
            progress=Ui.At(panel,Ui.Panel(Ui.Mint,2),26,124,0,4);

            var paper=Ui.At(panel,Ui.Panel("#10151E",12,0,"#303947"),24,144,405,447);
            surface=new Grid {Margin=new Thickness(6,1,6,1),ClipToBounds=true};
            paper.Child=surface;
            surface.Children.Add(highlights);
            gutter.Width=37; gutter.HorizontalAlignment=HorizontalAlignment.Left;
            surface.Children.Add(gutter);
            input=Ui.Input();
            input.FontSize=14;
            input.FontFamily=new FontFamily("Microsoft YaHei UI, Segoe UI");
            input.AcceptsReturn=true;
            input.AcceptsTab=false;
            input.VerticalContentAlignment=VerticalAlignment.Top;
            input.Margin=new Thickness(37,0,0,0);
            input.VerticalScrollBarVisibility=ScrollBarVisibility.Hidden;
            input.HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden;
            input.TextWrapping=TextWrapping.NoWrap;
            input.Background=Ui.Brush("Transparent");
            input.UndoLimit=128;
            TextBlock.SetLineHeight(input,LineHeight);
            TextBlock.SetLineStackingStrategy(input,LineStackingStrategy.BlockLineHeight);
            input.TextChanged+=(s,e)=> {
                if(loading || IsHistory) return;
                Selected.Update(input.Text,true);
                state.Commit(Selected);
                save();
                RefreshRows();
            };
            input.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>DrawGutter()));
            input.PreviewMouseWheel+=(s,e)=> {
                input.ScrollToVerticalOffset(input.VerticalOffset-Math.Sign(e.Delta)*LineHeight*3);
                e.Handled=true;
            };
            surface.Children.Add(input);
            emptyHistory=Ui.Center(surface,Ui.Label("当天没有保存的待办",14,Ui.Muted));
            emptyHistory.IsHitTestVisible=false;
            gutter.MouseWheel+=(s,e)=>input.ScrollToVerticalOffset(input.VerticalOffset-Math.Sign(e.Delta)*LineHeight*3);

            Ui.At(panel,Ui.Label("悬浮样式",15,Ui.White,true),456,90);
            large=Mode(panel,false,456);
            small=Mode(panel,true,580);
            Ui.At(panel,Ui.Label("背景不透明度",13,Ui.Muted),456,212);
            opacityLabel=Ui.At(panel,Ui.Label("",13,Ui.Mint,true),633,212,64);
            opacityLabel.TextAlignment=TextAlignment.Right;
            var slider=Ui.At(panel,new Slider {Minimum=0,Maximum=100,Value=state.Opacity,
                TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Cursor=Cursors.Hand},454,240,246,22);
            slider.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
              <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Slider'>
                <Grid><Border Height='4' Background='#364050' CornerRadius='2'/>
                  <Track Name='PART_Track'>
                   <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge'>
                    <RepeatButton.Template><ControlTemplate><Border Height='4' CornerRadius='2' Background='#85E8C8'/></ControlTemplate></RepeatButton.Template>
                   </RepeatButton></Track.DecreaseRepeatButton>
                   <Track.Thumb><Thumb Width='15' Height='15'><Thumb.Template><ControlTemplate><Ellipse Fill='#B7F9E5'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                   <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Opacity='0'/></Track.IncreaseRepeatButton>
                  </Track>
                </Grid>
              </ControlTemplate>");
            slider.ValueChanged+=(s,e)=> { state.Opacity=(int)slider.Value; opacityLabel.Text=state.Opacity+"%"; save(); };
            opacityLabel.Text=state.Opacity+"%";
            Ui.At(panel,Ui.Label("显示位置",13,Ui.Muted),456,279);
            screen=Ui.At(panel,Ui.Button("",CycleScreen),533,272,165,34);
            screen.ToolTip="点击切换显示器";
            Ui.At(panel,Ui.Panel(Ui.Edge,1),456,324,242,1);

            Ui.At(panel,Ui.Label("每日模板",15,Ui.White,true),456,343);
            template=Ui.At(panel,Ui.Label("",13,Ui.Muted),456,377,240);
            chooseTemplate=Ui.At(panel,Ui.Button("选择模板",ChoosePlan),456,410,116,37);
            saveTemplate=Ui.At(panel,Ui.Button("存为模板",SavePlan),580,410,118,37);
            Ui.At(panel,Ui.Label("新的一天自动套用，完成状态清空",12,Ui.Dim),456,459,244);
            Ui.At(panel,Ui.Panel(Ui.Edge,1),456,493,242,1);
            Ui.At(panel,Ui.Label("快捷操作",14,Ui.White,true),456,502);
            var customize=Ui.At(panel,Ui.Button("自定义快捷键",()=>{if(CustomizeKeys!=null) CustomizeKeys();}),594,498,104,26);
            customize.Foreground=Ui.Brush(Ui.Mint);
            customize.FontSize=12;
            editShortcut=Shortcut(panel,"编辑 / 锁定",528);
            doneShortcut=Shortcut(panel,"勾选当前任务",551);
            modeShortcut=Shortcut(panel,"切换大小版",574);
            status=Ui.At(panel,Ui.Label("本地自动保存",12,Ui.Muted),26,614,454);
            Ui.At(panel,Ui.Label("Esc",12,Ui.Dim),504,616);
            Ui.At(panel,Ui.Button("锁定悬浮窗",CloseAndLock,true),546,603,152,41);
            PreviewKeyDown+=(s,e)=> {
                if(e.Key==Key.Escape) {e.Handled=true; if(CancelVoice!=null) CancelVoice(); else CloseAndLock();}
                if(!Busy && e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control) {
                    e.Handled=true;
                    Toggle(input.GetLineIndexFromCharacterIndex(input.CaretIndex));
                }
            };
            Closing+=(s,e)=>{ if(!Quitting) {e.Cancel=true; CloseAndLock();} };
            Loaded+=(s,e)=> { input.Focus(); DrawGutter(); };
        }
        public bool Quitting;
        void CloseAndLock() { if(!Busy && IsVisible) finish(); }
        public void SetShortcuts(string edit,string done,string mode) {
            editShortcut.Text=string.IsNullOrEmpty(edit)?"单击托盘图标 / Esc":edit;
            doneShortcut.Text=string.IsNullOrEmpty(done)?"托盘菜单":done;
            modeShortcut.Text=string.IsNullOrEmpty(mode)?"托盘菜单":mode;
        }
        TextBlock Shortcut(Grid panel,string label,int y) {
            Ui.At(panel,Ui.Label(label,12,Ui.Muted),456,y);
            var t=Ui.At(panel,Ui.Label("",12,Ui.White,true),565,y,132);
            t.TextAlignment=TextAlignment.Right;
            return t;
        }
        Button Mode(Grid panel,bool mini,int x) {
            var b=Ui.At(panel,Ui.Button("",()=>{ state.Compact=mini; RefreshSettings(); save(); }),x,129,mini?118:116,65);
            var content=new StackPanel {Orientation=Orientation.Horizontal};
            var icon=new Grid { Width=mini?15:27, Height=30,Margin=new Thickness(0,0,10,0) };
            for(int i=0;i<3;i++) {
                string tone=Ui.Colors[i*5];
                if(mini) Ui.At(icon,Ui.Dot(tone,5),5,3+i*10,5,5);
                else Ui.At(icon,Ui.Panel(tone,2),1,4+i*10,i==1?17:24,3);
            }
            content.Children.Add(icon);
            content.Children.Add(Ui.Label(mini?"小版":"大版",14,Ui.White,true));
            b.Content=content;
            b.ToolTip=mini?"仅显示圆点，悬停查看任务":"显示时间和任务文字";
            return b;
        }
        void CycleScreen() {
            var all=Forms.Screen.AllScreens;
            state.Display=all[(Array.FindIndex(all,s=>s.DeviceName==Ui.Screen(state).DeviceName)+1)%all.Length].DeviceName;
            save(); RefreshSettings();
        }
        public void RefreshSettings() {
            foreach(var b in new[]{large,small}) {
                bool active=state.Compact==(b==small);
                b.Background=Ui.Brush(active?"#203834":Ui.Surface);
                b.BorderBrush=Ui.Brush(active?Ui.Mint:Ui.Edge);
                b.BorderThickness=new Thickness(1);
            }
            screen.Content=Ui.ScreenName(Ui.Screen(state))+(Forms.Screen.AllScreens.Length>1?"    ⇄":"");
            template.Text="默认使用   "+state.DefaultPlan().Name;
            template.ToolTip=template.Text;
        }
        public void Open() {
            new WindowInteropHelper(this).EnsureHandle();
            var work=Ui.Screen(state).WorkingArea;
            double factor=Math.Min(1,Math.Min((work.Height/Ui.Scale(this)-24)/660,(work.Width/Ui.Scale(this)-24)/726));
            Width=726*factor; Height=660*factor;
            Ui.Position(this,state,.5,.5,0);
            Navigate(state.Today.CalendarDate);
            Show(); Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            input.Focus();
        }
        public void Navigate(DateTime target) {
            if(noticeEnd!=DateTime.MaxValue) noticeEnd=DateTime.MinValue;
            var key=State.DateKey(target);
            Selected=target.Date<state.Today.CalendarDate
                ? (state.Days.FirstOrDefault(d=>d.Date==key) ?? new Day {Date=key})
                : state.Preview(target);
            Reload();
            Tick();
        }
        public void DayChanged(Day old) {
            if(Selected==old || Selected.CalendarDate==state.Today.CalendarDate) {
                Navigate(state.Today.CalendarDate);
                SetNotice("已切换到新一天的计划");
            } else RefreshRows();
        }
        void PickDate() {
            Busy=true;
            try {
                var choice=Dialogs.PickDay(this,state);
                if(choice.HasValue) Navigate(choice.Value);
            } finally {Busy=false;}
        }
        internal void Review(string text,Draft draft) {
            Busy=true;
            var side=Ui.At(panel,Ui.Panel(Ui.Dark,10),446,80,266,515);
            var controls=panel.Children.Cast<UIElement>().Where(c=>c!=side && c.IsEnabled).ToList();
            foreach(var c in controls) c.IsEnabled=false;
            var body=new Grid(); side.Child=body;
            Ui.At(body,Ui.Label("识别文字",14,Ui.Muted,true),10,10);
            Ui.At(body,Ui.Label("待确认的变更",14,Ui.Mint,true),10,162);
            Action<string,int,int> show=(value,y,height)=>{
                var box=Ui.Input();box.IsReadOnly=true;box.Text=value;box.TextWrapping=TextWrapping.Wrap;
                box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                box.VerticalContentAlignment=VerticalAlignment.Top;
                box.Padding=new Thickness(9);TextBlock.SetLineHeight(box,23);
                Ui.At(body,box,10,y,242,height);
            };
            show(text,40,106);show(string.Join("\r\n",draft.Changes),192,253);
            Action cancel=()=>{
                panel.Children.Remove(side);
                foreach(var c in controls) c.IsEnabled=true;
                CancelVoice=null;Busy=false;RefreshRows();
            };
            CancelVoice=cancel;
            Ui.At(body,Ui.Button("取消",cancel),10,465,94,39);
            Ui.At(body,Ui.Button("确认应用",()=>{
                var result=draft.Apply();
                cancel();save();Navigate(result.CalendarDate);SetNotice("已应用到 "+result.Date);
            },true),113,465,139,39);
        }
        public void Reload() {
            loading=true;
            input.IsReadOnly=IsHistory;
            input.IsUndoEnabled=false;
            input.Text=Selected.Text;
            input.IsUndoEnabled=true;
            input.ScrollToHome();
            loading=false;
            RefreshSettings(); RefreshRows();
        }
        public void RefreshRows() {
            var rows=Selected.Slots();
            var d=Selected.CalendarDate;
            bool live=Selected.Date==state.Today.Date;
            bool history=IsHistory;
            previous.IsEnabled=d>DateTime.MinValue;
            today.IsEnabled=!live;
            voice.IsEnabled=chooseTemplate.IsEnabled=saveTemplate.IsEnabled=!history;
            emptyHistory.Visibility=history && rows.Count==0?Visibility.Visible:Visibility.Collapsed;
            next.IsEnabled=d<DateTime.MaxValue.Date;
            heading.Text=history?"历史记录 · 只读":live?"今日待办":"未来计划";
            date.Content=d.ToString("yyyy.MM.dd   ddd  ▾",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
            int total=rows.Count(r=>r.HasTask), done=rows.Count(r=>r.Completed);
            count.Text=total==0?"暂无任务":done+" / "+total+"  已完成";
            progress.Width=total==0?0:401.0*done/total;
            DrawGutter();
        }
        public void SetNotice(string text,bool permanent=false) {
            notice=text;
            noticeEnd=permanent?DateTime.MaxValue:DateTime.UtcNow.AddSeconds(4);
            Tick();
        }
        public void Tick() {
            status.Text=DateTime.UtcNow<noticeEnd?notice:IsHistory?"历史记录仅供查看    ·    点击「今天」返回当前日程":Selected!=null && Selected.Date!=state.Today.Date?
                "正在编辑 "+Selected.Date+"    ·    锁定后悬浮窗仍显示今天":"本地自动保存    ·    点圆圈标记完成，直接输入修改计划";
        }
        void Toggle(int index) {
            if(IsHistory || index<0 || index>=Selected.Rows.Count) return;
            var row=Selected.Rows[index];
            if(!Slot.Parse(row.Text).HasTask) {SetNotice("填写任务内容后即可勾选，纯时间段不计入进度");return;}
            row.Done=!row.Done;
            state.Commit(Selected); save(); RefreshRows();
        }
        void DrawGutter() {
            highlights.Children.Clear(); gutter.Children.Clear();
            if(Selected==null) return;
            var rows=Selected.Slots();
            for(int i=0;i<rows.Count;i++) {
                var row=rows[i];
                double y=row.Index*LineHeight-input.VerticalOffset;
                if(y < -LineHeight || y>445) continue;
                bool current=Selected.Date==state.Today.Date && row.Active(DateTime.Now);
                var color=row.Completed?Ui.Dim:Ui.Colors[i%Ui.Colors.Length];
                if(current || row.Completed) {
                    var band=Ui.Panel("Transparent",5);
                    band.Background=Ui.Brush(color,current?.15:.07);
                    band.Width=390; band.Height=LineHeight;
                    Canvas.SetTop(band,y);
                    highlights.Children.Add(band);
                }
                if(!row.HasTask) {
                    var dot=Ui.Dot(color,6);
                    Canvas.SetLeft(dot,14);Canvas.SetTop(dot,y+10);
                    dot.ToolTip="空闲时段，不计入完成进度";
                    gutter.Children.Add(dot);
                    continue;
                }
                int idx=row.Index;
                var btn=Ui.Button("",()=>Toggle(idx));
                btn.Background=Ui.Brush("Transparent"); btn.Width=34; btn.Height=LineHeight;
                btn.Focusable=false;
                btn.IsHitTestVisible=!IsHistory;
                var circle=new Grid();
                Ui.Center(circle,new Ellipse {Width=14,Height=14,StrokeThickness=1.5,
                    Stroke=Ui.Brush(color),Fill=Ui.Brush(color,row.Completed?1:.06)});
                if(row.Completed) Ui.Center(circle,Ui.Label("✓",11,Ui.Dark,true));
                btn.Content=circle;
                btn.ToolTip=row.Completed?"取消完成":"标记完成";
                Canvas.SetTop(btn,y);
                gutter.Children.Add(btn);
            }
        }
        void SavePlan() {
            if(IsHistory) return;
            if(Selected.Slots().Count==0) { SetNotice("请先输入至少一行计划"); return; }
            Busy=true;
            try { Dialogs.Save(this,state); } finally {Busy=false;}
            save(); RefreshSettings();
        }
        void ChoosePlan() {
            if(IsHistory) return;
            Busy=true;
            bool applied;
            try { applied=Dialogs.Choose(this,state); } finally {Busy=false;}
            save();
            if(applied) { state.Commit(Selected); Reload(); }
            else if(!state.Days.Contains(Selected)) Navigate(Selected.CalendarDate);
            else RefreshSettings();
        }
    }
}
