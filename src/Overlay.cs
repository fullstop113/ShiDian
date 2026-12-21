using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;

namespace ShiDian {
    class Glass : Window {
        public Glass() {
            Ui.Shell(this,1,1);
            ShowInTaskbar=false;
            ShowActivated=false;
            Topmost=true;
            Focusable=false;
            IsHitTestVisible=false;
            SourceInitialized+=(s,e)=>Native.PassThrough(this);
        }
    }

    class Overlay : Glass {
        readonly State state;
        readonly Glass tip=new Glass();
        List<Slot> rows;
        int visibleCount, split;
        const int Gap=11;
        double RowTop(int index) {return Pad+pitch*index+(split>0 && index>=split?Gap:0);}
        internal static List<Slot> Group(List<Slot> source,DateTime now,int capacity,out int divider) {
            var timed=source.Where(r=>r.Start>=0).ToList();
            var free=source.Where(r=>r.Start<0).ToList();
            int reserve=Math.Min(free.Count,Math.Max(1,capacity/3));
            int take=Math.Min(timed.Count,capacity-reserve);
            int active=timed.FindIndex(r=>r.Active(now));
            if(active<0) active=timed.FindIndex(r=>r.HasTask && !r.Completed);
            int start=Math.Max(0,Math.Min(timed.Count-take,active-take/2));
            var result=timed.Skip(start).Take(take).ToList();
            divider=take>0 && free.Count>0?take:0;
            result.AddRange(free.Take(capacity-take));
            return result;
        }
        double pitch, timeWidth;
        bool minutes;
        int hover=-1;
        DateTime hintUntil;
        const int Pad=8;
        const string Grey="#A5ADBA";
        public Overlay(State data) {
            state=data;
            Title="时点 · 今日待办";
            new WindowInteropHelper(this).EnsureHandle();
        }
        public void Dismiss() { tip.Hide(); hover=-1; Hide(); }
        public void Finish() { tip.Close(); Close(); }
        public void Render(DateTime now) {
            tip.Hide(); hover=-1;
            var source=state.Today.Slots();
            bool mini=state.Compact;
            var screen=Ui.Screen(state).WorkingArea;
            bool both=source.Any(r=>r.Start<0) && source.Any(r=>r.Start>=0);
            double available=screen.Height/Ui.Scale(this)-42-2*Pad-(both?Gap:0);
            pitch=mini?20:27;
            if(source.Count>0 && pitch*source.Count>available)
                pitch=Math.Max(mini?12:21,Math.Floor(available/source.Count));
            rows=Group(source,now,Math.Max(2,(int)(available/pitch)),out split);
            visibleCount=Math.Max(1,rows.Count);
            minutes=rows.Any(r=>r.Start>=0 && (r.Start%60!=0 || r.End%60!=0));
            timeWidth=minutes?112:68;
            double width=166;
            foreach (var row in rows) {
                var label=Ui.Label(row.Title,14,Ui.White,true);
                label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                width=Math.Max(width,(row.Start<0?0:timeWidth)+label.DesiredSize.Width+54);
            }
            Width=mini?32:Math.Min(Math.Ceiling(width),340);
            Height=RowTop(visibleCount)+Pad;
            var frame=Ui.Panel("#111724",mini?16:14);
            frame.Background=Ui.Brush("#101622",state.Opacity/100.0);
            frame.BorderBrush=Ui.Brush("#FFFFFF",state.Opacity==0?0:.13);
            frame.BorderThickness=new Thickness(1);
            var panel=new Grid { Margin=new Thickness(0,Pad-1,0,Pad-1) };
            frame.Child=panel;
            for(int i=0;i<visibleCount;i++) {
                if(split>0 && i==split) {
                    panel.RowDefinitions.Add(new RowDefinition {Height=new GridLength(Gap)});
                    var rule=new Border {Height=1,Background=Ui.Brush("#CFDEEE",.5),
                        VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(mini?6:13,0,mini?6:13,0)};
                    Grid.SetRow(rule,i);panel.Children.Add(rule);
                }
                panel.RowDefinitions.Add(new RowDefinition {Height=new GridLength(pitch)});
                Slot row=rows.Count==0?null:rows[i];
                string color=row==null?Ui.Muted:row.Completed?Grey:Ui.Colors[row.Index%Ui.Colors.Length];
                bool current=row!=null && row.Active(now);
                var line=new Grid { Margin=new Thickness(mini?0:5,0,mini?0:5,0) };
                Grid.SetRow(line,i+(split>0 && i>=split?1:0));
                panel.Children.Add(line);
                if(mini) {
                    if(current) Ui.Center(line,new Ellipse {Width=Math.Min(16,pitch-1),Height=Math.Min(16,pitch-1),
                        Stroke=Ui.Brush(color),StrokeThickness=1.5,Fill=Ui.Brush(color,.16)});
                    Ui.Center(line,Ui.Dot(color,current?8:7));
                    continue;
                }
                if(row==null) {
                    Ui.Center(line,Ui.Label("今天暂无待办",13));
                    continue;
                }
                if(current) {
                    line.Children.Add(Ui.Panel("Transparent",7));
                    ((Border)line.Children[0]).Background=Ui.Brush(color,.19);
                    line.Children.Add(new Border {Width=3, CornerRadius=new CornerRadius(2), Background=Ui.Brush(color),
                        HorizontalAlignment=HorizontalAlignment.Left,Height=15});
                }
                var grid=new Grid { Margin=new Thickness(10,0,8,0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(row.Start<0?0:timeWidth)});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
                grid.Effect=new System.Windows.Media.Effects.DropShadowEffect {
                    Color=Colors.Black,Opacity=.8,BlurRadius=3,ShadowDepth=1,Direction=270
                };
                line.Children.Add(grid);
                var time=Ui.Label(row.Time(minutes),14,color,current);
                time.FontFamily=Ui.Mono;
                grid.Children.Add(time);
                var title=Ui.Label(row.Title,14,color,current);
                if(row.Completed) title.TextDecorations=TextDecorations.Strikethrough;
                Grid.SetColumn(title,1);
                grid.Children.Add(title);
                if(row.Completed || (current && row.Title=="")) {
                    var marker=Ui.Label(row.Completed?"✓":"现在",12,color,true);
                    Grid.SetColumn(marker,2);
                    grid.Children.Add(marker);
                }
            }
            if(source.Count>rows.Count && !mini)
                panel.Children.Add(new Border {Width=2,Background=Ui.Brush(Ui.Muted),HorizontalAlignment=HorizontalAlignment.Right,
                    Height=pitch-4,Margin=new Thickness(0,0,2,0)});
            Content=frame;
            Ui.Position(this,state,1,0,20);
        }
        public void Hint(string title,string detail,int seconds=5) {
            if(!IsVisible) return;
            hintUntil=DateTime.UtcNow.AddSeconds(seconds);
            hover=-2;
            ShowTip(title,detail,Ui.Mint,0);
        }
        void ShowTip(string head,string content,string color,int i) {
            var frame=Ui.Panel("#F5161D29",11,12,"#444E60");
            var body=new StackPanel {MaxWidth=285};
            var heading=Ui.Label(head,12,color,true);
            var detail=Ui.Label(content,14);
            detail.TextWrapping=TextWrapping.Wrap;
            detail.MaxHeight=136;
            detail.Margin=new Thickness(0,4,0,0);
            body.Children.Add(heading); body.Children.Add(detail);
            frame.Child=body;
            frame.Measure(new Size(330,210));
            tip.Width=Math.Ceiling(frame.DesiredSize.Width)+3;
            tip.Height=Math.Ceiling(frame.DesiredSize.Height)+1;
            tip.Content=frame;
            var screen=Ui.Screen(state).WorkingArea;
            tip.Left=Left-tip.Width-9;
            tip.Top=Math.Max(Top,Math.Min(screen.Bottom/Ui.Scale(this)-tip.Height-8,Top+RowTop(i)+pitch/2-tip.Height/2));
            if(!tip.IsVisible) tip.Show();
        }
        public void Poll(DateTime now) {
            if(!IsVisible || rows==null) return;
            if(hover==-2 && DateTime.UtcNow<hintUntil) return;
            var cursor=Forms.Cursor.Position;
            HoverAt(now,PointFromScreen(new Point(cursor.X,cursor.Y)));
        }
        internal void HoverAt(DateTime now,Point pt) {
            double y=pt.Y-Pad;
            if(split>0 && y>=split*pitch) y=y<split*pitch+Gap?-1:y-Gap;
            int i=(int)Math.Floor(y/pitch);
            if(pt.X<0 || pt.X>=Width || i<0 || i>=visibleCount || rows.Count==0) i=-1;
            if(i>=0 && !state.Compact && !Clipped(rows[i])) i=-1;
            if(hover==i) return;
            hover=i;
            if(i<0) { tip.Hide(); return; }
            var row=rows[i];
            string status=!row.HasTask?"空闲":row.Completed?"已完成":row.Active(now)?"进行中":"待办";
            string header=(row.Start<0?"":row.Time(true)+"    ·    ")+status;
            ShowTip(header,row.Title==""?"暂未安排":row.Title,row.Completed?Grey:Ui.Colors[row.Index%Ui.Colors.Length],i);
        }
        bool Clipped(Slot slot) {
            if(Width<340) return false;
            var t=Ui.Label(slot.Title,14,Ui.White,true);
            t.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            return t.DesiredSize.Width+(slot.Start<0?0:timeWidth)+48>Width;
        }
    }
}
