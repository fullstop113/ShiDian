using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ShiDian {
    class Dialogs {
        static Window Build(Window owner,string title,int height,out Grid panel) {
            var dialog=new Window { Owner=owner, Title=title, WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ShowInTaskbar=false };
            Ui.Shell(dialog,404,height);
            var frame=Ui.Panel("#1B2230",15,0,"#465165");
            dialog.Content=frame;
            panel=new Grid();
            frame.Child=panel;
            Ui.At(panel,Ui.Label(title,17,Ui.White,true),22,20);
            Ui.Drag(dialog,panel,350);
            Ui.At(panel,Ui.CloseButton(dialog.Close),353,13,34,34);
            dialog.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape) dialog.Close();};
            return dialog;
        }
        public static DateTime? PickDay(Editor owner,State state) {
            Grid root;
            var w=Build(owner,"选择日期",423,out root);
            DateTime? choice=null;
            var first=state.Today.CalendarDate;
            var selected=owner.Selected.CalendarDate;
            var month=new DateTime(selected.Year,selected.Month,1);
            var title=Ui.At(root,Ui.Label("",16,Ui.White,true),72,68,258);
            title.TextAlignment=TextAlignment.Center;
            var dates=Ui.At(root,new Grid(),21,139,361,226);
            Action draw=null;
            var back=Ui.At(root,Ui.Button("‹",()=>{month=month.AddMonths(-1);draw();}),24,62,40,32);
            var next=Ui.At(root,Ui.Button("›",()=>{month=month.AddMonths(1);draw();}),338,62,40,32);
            for(int i=0;i<7;i++) {
                var label=Ui.At(root,Ui.Label("一二三四五六日"[i].ToString(),13,Ui.Muted),22+i*52,109,46);
                label.TextAlignment=TextAlignment.Center;
            }
            draw=()=>{
                dates.Children.Clear();
                title.Text=month.ToString("yyyy 年 M 月");
                back.IsEnabled=month>DateTime.MinValue;
                next.IsEnabled=month.Year<9999 || month.Month<12;
                int offset=((int)month.DayOfWeek+6)%7;
                for(int i=0;i<DateTime.DaysInMonth(month.Year,month.Month);i++) {
                    var day=month.AddDays(i);
                    int pos=i+offset;
                    var b=Ui.At(dates,Ui.Button(day.Day.ToString(),()=>{choice=day;w.Close();},day==selected),
                        1+pos%7*52,pos/7*37,46,32);
                    if(day<first) b.ToolTip="查看历史记录（只读）";
                    if(day!=selected) {
                        bool planned=state.Days.Any(d=>d.Date==State.DateKey(day));
                        b.Background=Ui.Brush(planned?"#25403E":"Transparent");
                        if(planned) b.Foreground=Ui.Brush(Ui.Mint);
                    }
                }
            };
            draw();
            Ui.At(root,Ui.Label("深绿色有记录，过去日期只读",12,Ui.Muted),24,381);
            Ui.At(root,Ui.Button("回到今天",()=>{choice=first;w.Close();}),269,372,108,34);
            w.ShowDialog();
            return choice;
        }
        internal static Window Guide(string shortcut,Action start) {
            Grid panel;
            var w=Build(null,"时点   /   三步上手",375,out panel);
            w.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            w.ShowInTaskbar=true;
            string[] titles={"打开编辑器","每行写一件事","勾选完成，按 Esc 锁定"};
            string[] details={
                "单击托盘的绿色圆环"+(string.IsNullOrEmpty(shortcut)?"。":"，或按 "+shortcut+"。"),
                "试试「9-10 开会」。只写「取快递」会分到下方。",
                "点行首圆圈标记完成。锁定后鼠标可穿透悬浮窗。"
            };
            for(int i=0;i<3;i++) {
                int y=71+i*75;
                var dot=Ui.At(panel,Ui.Panel("#24423F",14),22,y,28,28);
                var n=Ui.Label((i+1).ToString(),14,Ui.Mint,true);
                n.TextAlignment=TextAlignment.Center;dot.Child=n;
                Ui.At(panel,Ui.Label(titles[i],15,Ui.White,true),62,y+3);
                var desc=Ui.At(panel,Ui.Label(details[i],12,Ui.Muted),62,y+30,321);
                desc.TextWrapping=TextWrapping.Wrap;
            }
            Ui.At(panel,Ui.Button("稍后再说",w.Close),22,311,112,40);
            Ui.At(panel,Ui.Button("打开编辑器",()=>{w.Close();start();},true),145,311,235,40).IsDefault=true;
            return w;
        }
        public static void Save(Editor owner,State state) {
            Grid root;
            var w=Build(owner,"存为模板",254,out root);
            Ui.At(root,Ui.Label("模板名称",13,Ui.Muted),23,64);
            var name=Ui.Input();
            name.MaxLength=32;
            name.Padding=new Thickness(9,0,9,0);
            var frame=Ui.At(root,Ui.Panel("#10151E",7,2,Ui.Edge),22,91,358,39);
            frame.Child=name;
            int n=1;
            while(state.Plans.Any(p=>p.Name=="我的作息 "+n)) n++;
            name.Text="我的作息 "+n;
            var check=Ui.At(root,new CheckBox { Content="设为每日默认模板",IsChecked=state.Plans.Count==0 && state.DefaultName==State.BuiltIn && !state.SystemDefault,FontSize=13,Foreground=Ui.Brush(Ui.White),
                VerticalContentAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand },23,149);
            var feedback=Ui.At(root,Ui.Label("只保存计划内容",12,Ui.Muted),23,205,172);
            Ui.At(root,Ui.Button("取消",w.Close),201,194,82,37);
            var button=Ui.At(root,Ui.Button("保存",()=>{
                string key=name.Text.Trim();
                if(key=="") {feedback.Text="请输入模板名称"; return;}
                Plan existing=state.Plans.FirstOrDefault(p=>string.Equals(p.Name,key,StringComparison.OrdinalIgnoreCase));
                if(existing==null && State.SystemPlans.Any(p=>p.Name==key)) {feedback.Text="系统模板已用此名称";return;}
                if(existing!=null) {
                    if(MessageBox.Show(w,"覆盖已保存的「"+existing.Name+"」？","更新模板",MessageBoxButton.YesNo,
                        MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    existing.Text=owner.Selected.Text;
                    key=existing.Name;
                } else {existing=new Plan(key,owner.Selected.Text);state.Plans.Add(existing);}
                if(check.IsChecked==true) state.SetDefault(existing);
                owner.SetNotice("已保存模板「"+key+"」");
                w.Close();
            },true),293,194,87,37);
            button.IsDefault=true;
            w.Loaded+=(s,e)=>{name.Focus();name.SelectAll();};
            w.ShowDialog();
        }
        public static bool Choose(Editor owner,State state) {
            Grid root;
            var w=Build(owner,"选择模板",442,out root);
            bool applied=false;
            Ui.At(root,Ui.Label("设为每日默认或套用到 "+owner.Selected.Date,13,Ui.Muted),23,60);
            var list=Ui.At(root,new ListBox {Background=Ui.Brush("#10151E"),BorderThickness=new Thickness(0),
                FontSize=14,Foreground=Ui.Brush(Ui.White),Padding=new Thickness(4),HorizontalContentAlignment=HorizontalAlignment.Stretch},
                22,96,358,208);
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            list.ItemContainerStyle=(Style)System.Windows.Markup.XamlReader.Parse(@"
                <Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ListBoxItem'>
                 <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
                  <Border Name='bg' Padding='10' CornerRadius='6' Background='Transparent'><ContentPresenter/></Border>
                  <ControlTemplate.Triggers>
                   <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='#293444'/></Trigger>
                   <Trigger Property='IsSelected' Value='True'><Setter TargetName='bg' Property='Background' Value='#245047'/></Trigger>
                  </ControlTemplate.Triggers>
                 </ControlTemplate></Setter.Value></Setter>
                </Style>");
            var note=Ui.At(root,Ui.Label("",12,Ui.Muted),23,322,355);
            var plans=state.AllPlans().ToList();
            Func<Plan> selected=()=>list.SelectedIndex<0?null:plans[list.SelectedIndex];
            Action<Plan> refill=focus=>{
                list.Items.Clear();
                var current=state.DefaultPlan();
                foreach(var p in plans) {
                    bool mine=state.Plans.Contains(p);
                    var item=new Grid();
                    item.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(52)});
                    item.ColumnDefinitions.Add(new ColumnDefinition());
                    item.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
                    item.Children.Add(Ui.Label(mine?"我的":"系统",12,mine?Ui.Mint:Ui.Muted));
                    var title=Ui.Label(p.Name,14,Ui.White,p==current);
                    Grid.SetColumn(title,1);item.Children.Add(title);
                    if(p==current) {
                        var badge=Ui.Label("每日默认",12,Ui.Mint);
                        Grid.SetColumn(badge,2);item.Children.Add(badge);
                    }
                    item.ToolTip=p.Name+"\n"+p.Text;
                    list.Items.Add(item);
                }
                list.SelectedIndex=plans.IndexOf(focus);
                list.ScrollIntoView(list.SelectedItem);
            };
            var remove=Ui.At(root,Ui.Button("删除",()=>{
                Plan plan=selected();
                if(plan==null || !state.Plans.Contains(plan)) return;
                if(MessageBox.Show(w,"删除模板「"+plan.Name+"」？","删除模板",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                plans.Remove(plan); state.RemovePlan(plan); refill(state.DefaultPlan());
            }),22,378,72,39);
            var set=Ui.At(root,Ui.Button("设为每日默认",()=>{
                if(selected()==null) return;
                state.SetDefault(selected());
                refill(state.DefaultPlan());
                note.Text="已设为每日默认，已保存的计划保持不变";
            }),105,378,123,39);
            Ui.At(root,Ui.Button("套用到所选日",()=>{
                if(selected()==null) return;
                if(MessageBox.Show(w,"用「"+selected().Name+"」替换 "+owner.Selected.Date+" 的计划并清空勾选？",
                    "套用模板",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                owner.Selected.Update(selected().Text,false);
                applied=true; w.Close();
            },true),239,378,141,39);
            list.SelectionChanged+=(s,e)=>{
                var plan=selected();
                if(plan==null) return;
                remove.IsEnabled=state.Plans.Contains(plan);
                set.IsEnabled=plan!=state.DefaultPlan();
                var rows=plan.Text.Split('\n').Where(t=>!string.IsNullOrWhiteSpace(t)).ToArray();
                note.Text=rows.Length+" 行   ·   "+rows.Count(t=>Slot.Parse(t).HasTask)+" 项任务   ·   悬停预览内容";
            };
            refill(state.Plans.Contains(state.DefaultPlan())?state.DefaultPlan():plans[0]);
            w.ShowDialog();
            return applied;
        }
    }
}
