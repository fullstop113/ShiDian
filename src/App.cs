using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace ShiDian {
    class Program {
        const string Instance="Local\\ShiDianTodo.App.v1";
        const string OpenEvent="Local\\ShiDianTodo.Edit.v1";
        internal static void NotifyExisting(EventWaitHandle signal,bool automatic) {
            if(!automatic) signal.Set();
        }
        [STAThread]
        public static void Main(string[] args) {
            bool automatic=args.Contains("--startup");
            bool first;
            using(var gate=new Mutex(true,Instance,out first)) {
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,OpenEvent)) {
                    if(!first) {NotifyExisting(signal,automatic); return;}
                    try {
                        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                        var store=new Store(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShiDianTodo"));
                        using(var controller=new Controller(store,signal,new Startup(Forms.Application.ExecutablePath),automatic)) {
                            app.Run();
                        }
                    } catch(Exception ex) {
                        MessageBox.Show("时点未能正常运行。请检查本地数据目录或重新启动程序。\n\n"+ex.Message,
                            "时点",MessageBoxButton.OK,MessageBoxImage.Error);
                    }
                }
            }
        }
    }
    class Controller : IDisposable {
        readonly Store store;
        readonly State state;
        readonly Overlay overlay;
        readonly Editor editor;
        readonly EventWaitHandle signal;
        readonly Forms.NotifyIcon tray;
        readonly Forms.ContextMenuStrip menu;
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
        readonly IntPtr handle;
        readonly Forms.ToolStripMenuItem shortcuts;
        readonly Forms.ToolStripMenuItem edit,dictate;
        readonly VoiceSession voice;
        int voiceKey;
        int[] active=new int[4];
        DateTime refresh, saveAt;
        bool dirty,hidden,failed;
        Drawing.Rectangle work;
        readonly Forms.ToolStripMenuItem current,mode,hide;
        public Controller(Store storage,EventWaitHandle openSignal,Startup startup,bool automatic=false) {
            store=storage; signal=openSignal;
            state=store.Load();
            bool fresh=state.Days.Count==0;
            refresh=DateTime.Now;
            state.SelectDay(refresh);
            overlay=new Overlay(state);
            handle=new WindowInteropHelper(overlay).Handle;
            HwndSource.FromHwnd(handle).AddHook(Message);
            editor=new Editor(state,Changed,Lock);
            menu=new Forms.ContextMenuStrip {ShowImageMargin=false,ShowCheckMargin=true,Font=new Drawing.Font("Microsoft YaHei UI",10),
                Padding=new Forms.Padding(5)};
            edit=Add("解锁编辑",ToggleEditor);
            current=Add("完成当前任务",ToggleCurrent);
            mode=Add("切换模式",ToggleMode);
            hide=Add("隐藏悬浮窗",ToggleVisibility);
            voice=new VoiceSession(editor,state,()=>Edit());
            editor.StartVoice=()=>voice.Start(0);
            dictate=Add("语音待办",()=>voice.Start(0));
            Add("DeepSeek 密钥",voice.Configure);
            shortcuts=new Forms.ToolStripMenuItem("全局快捷键");
            menu.Items.Add(shortcuts);
            AddLayout("Alt + Q / W / E / V","QWE");
            AddLayout("Alt + 1 / 2 / 3 / 4","123");
            AddLayout("关闭全局快捷键","Off");
            var custom=new Forms.ToolStripMenuItem("自定义快捷键…") {Tag="Custom"};
            shortcuts.DropDownItems.Add(custom);
            custom.Click+=(s,e)=>Application.Current.Dispatcher.BeginInvoke(new Action(Customize));
            editor.CustomizeKeys=Customize;
            BindShortcuts(state.ShortcutKeys);
            menu.Items.Add(new Forms.ToolStripSeparator());
            Forms.ToolStripMenuItem launch=null;
            launch=Add("开机自动启动",()=>{
                try {
                    startup.Set(!launch.Checked);
                    launch.Checked=startup.Registered;
                } catch(Exception ex) {
                    MessageBox.Show("无法更改开机自动启动。"+ex.Message,"时点",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            });
            launch.ToolTipText="登录当前 Windows 账户时以锁定状态启动。若系统已禁用，请到任务管理器的启动应用中启用。";
            Add("三步上手",ShowGuide);
            var dataMenu=new Forms.ToolStripMenuItem("日程与备份");
            menu.Items.Add(dataMenu);
            dataMenu.DropDownItems.Add("导出日程和模板…",null,(s,e)=>Application.Current.Dispatcher.BeginInvoke(new Action(()=>Backup(false))));
            dataMenu.DropDownItems.Add("从备份恢复…",null,(s,e)=>Application.Current.Dispatcher.BeginInvoke(new Action(()=>Backup(true))));
            dataMenu.DropDownItems.Add("打开数据目录",null,(s,e)=>System.Diagnostics.Process.Start("explorer.exe","\""+store.Folder+"\""));
            Add("关于时点",()=>{
                if(MessageBox.Show("时点   v"+Release.Version+"\nMIT License  ·  fullstop113\n\n打开 GitHub 项目主页查看更新或反馈问题？",
                    "关于时点",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                    System.Diagnostics.Process.Start(Release.Home);
            });
            Add("退出时点",Quit);
            menu.Opening+=(s,e)=>{
                try {
                    launch.Checked=startup.Registered;
                    launch.Text="开机自动启动";
                    launch.Enabled=true;
                } catch(Exception) {
                    launch.Checked=false;
                    launch.Text="开机自动启动（无法读取）";
                    launch.Enabled=false;
                }
                dataMenu.Enabled=shortcuts.Enabled=!editor.Busy;
                var row=Active();
                current.Enabled=row!=null && !editor.Busy;
                current.Text=row!=null && row.Entry.Done?"撤销当前完成":"完成当前任务";
                edit.Text=editor.IsVisible?"锁定悬浮窗":"解锁编辑";
                mode.Text=state.Compact?"切换为大版":"切换为小版";
                hide.Text=hidden?"显示悬浮窗":"隐藏悬浮窗";
                hide.Enabled=!editor.IsVisible;
            };
            tray=new Forms.NotifyIcon {Text="时点 · 单击编辑，右键打开菜单",Icon=Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath),
                ContextMenuStrip=menu,Visible=true};
            try {
                if(!automatic) startup.Repair();
                launch.Checked=startup.Registered;
            } catch(Exception ex) {
                tray.ShowBalloonTip(5000,"时点 · 无法检查开机启动",ex.Message,Forms.ToolTipIcon.Warning);
            }
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left) Edit();};
            timer.Interval=TimeSpan.FromMilliseconds(100);
            timer.Tick+=(s,e)=>Tick();
            timer.Start();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
            Application.Current.SessionEnding+=(s,e)=>{editor.Quitting=true; Flush();};
            dirty=true; Flush();
            Repaint();
            if(fresh && !automatic) Application.Current.Dispatcher.BeginInvoke(new Action(ShowGuide));
        }
        void Backup(bool restore) {
            if(editor.Busy || !Flush()) return;
            editor.Busy=true;
            try {
                if(!restore) {
                    var dialog=new Microsoft.Win32.SaveFileDialog {Filter="时点日程 (*.xml)|*.xml",FileName="ShiDian-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".xml"};
                    if(dialog.ShowDialog()!=true) return;
                    store.Export(state,dialog.FileName);
                    MessageBox.Show("已导出日程和模板。备份包含明文待办，请妥善保管。","时点");
                    return;
                }
                var open=new Microsoft.Win32.OpenFileDialog {Filter="时点日程 (*.xml)|*.xml|自动备份 (*.bak)|*.bak"};
                if(open.ShowDialog()!=true) return;
                var data=store.ReadBackup(open.FileName);
                if(MessageBox.Show("即将用备份中的 "+data.Days.Count+" 天日程和 "+data.Plans.Count+" 个个人模板替换本机日程和模板。\n\n恢复前会在数据目录保留一份副本。确定继续？",
                    "恢复日程",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                store.Restore(state,data,DateTime.Now);
                if(editor.IsVisible) editor.Navigate(state.Today.CalendarDate);else Repaint();
                MessageBox.Show("已恢复日程和模板。","时点");
            } catch(Exception ex) {MessageBox.Show("无法完成备份操作。"+ex.Message,"时点",MessageBoxButton.OK,MessageBoxImage.Warning);}
            finally {editor.Busy=false;}
        }
        void ShowGuide() {
            if(editor.Busy) return;
            editor.Busy=true;
            bool start=false;
            try {
                var guide=Dialogs.Guide(edit.ShortcutKeyDisplayString,()=>start=true);
                if(editor.IsVisible) guide.Owner=editor;
                guide.ShowDialog();
            } finally {editor.Busy=false;}
            if(start) Edit();
        }
        void AddLayout(string label,string keys) {
            var choice=new Forms.ToolStripMenuItem(label) {Tag=keys};
            choice.Click+=(s,e)=>{
                BindShortcuts(keys);
                Changed(); Flush();
            };
            shortcuts.DropDownItems.Add(choice);
        }
        void Customize() {
            if(editor.Busy) return;
            editor.Busy=true;
            string old=state.ShortcutKeys;
            int[] saved=state.CustomKeys;
            var initial=Hotkeys.Valid(saved)?saved:Hotkeys.Preset(old);
            bool committed=false;
            // Let WPF receive our own combinations while the modal dialog is open.
            Action pause=()=>{
                for(int i=1;i<=4;i++) Native.UnregisterHotKey(handle,i);
                Array.Clear(active,0,active.Length);
            };
            try {
                pause();
                var dialog=new Hotkeys(editor.IsVisible?editor:null,initial,values=>{
                    int conflict=Hotkeys.Conflict(handle,values,active);
                    if(conflict>=0) return Hotkeys.Names[conflict]+" 已被占用或系统保留，请换一个组合。";
                    state.CustomKeys=values;
                    BindShortcuts("Custom");
                    bool ok=active.SequenceEqual(values);
                    if(ok) {Changed();if(Flush()) {committed=true;return null;}}
                    state.CustomKeys=saved;
                    state.ShortcutKeys=old;
                    pause();
                    return ok?"未能保存，已恢复原方案。":"快捷键注册失败，请更换组合。";
                },v=>{
                    if(!Hotkeys.Register(handle,80,v)) return true;
                    Native.UnregisterHotKey(handle,80);
                    return false;
                });
                dialog.ShowDialog();
            } finally {
                if(!committed) BindShortcuts(old);
                editor.Busy=false;
            }
        }
        void BindShortcuts(string keys) {
            if(keys=="Custom" && !Hotkeys.Valid(state.CustomKeys)) keys="QWE";
            if(keys!="Custom" && keys!="123" && keys!="Off") keys="QWE";
            state.ShortcutKeys=keys;
            foreach(Forms.ToolStripMenuItem item in shortcuts.DropDownItems)
                item.Checked=(string)item.Tag==keys;
            var actions=new[]{edit,current,mode,dictate};
            var values=keys=="Custom"?state.CustomKeys:Hotkeys.Preset(keys);
            for(int i=0;i<4;i++) Native.UnregisterHotKey(handle,i+1);
            for(int i=0;i<4;i++) {
                int code=values[i];
                if(!Hotkeys.Register(handle,i+1,code)) {
                    int fallback=keys=="123"?0x156:0x134;
                    code=i==3 && keys!="Custom" && keys!="Off" && Hotkeys.Register(handle,4,fallback)?fallback:0;
                }
                active[i]=code;
                actions[i].ShortcutKeyDisplayString=Hotkeys.Label(code);
            }
            voiceKey=active[3];
            editor.VoiceShortcut(dictate.ShortcutKeyDisplayString);
            editor.SetShortcuts(edit.ShortcutKeyDisplayString,current.ShortcutKeyDisplayString,mode.ShortcutKeyDisplayString);
        }
        Forms.ToolStripMenuItem Add(string label,Action action) {
            var item=new Forms.ToolStripMenuItem(label) {Padding=new Forms.Padding(4,6,4,6)};
            item.Click+=(s,e)=>Application.Current.Dispatcher.BeginInvoke(action);
            menu.Items.Add(item);
            return item;
        }
        IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled) {
            if(msg==0x312) {
                handled=true;
                if(w.ToInt32()==1) ToggleEditor();
                if(w.ToInt32()==2) ToggleCurrent();
                if(w.ToInt32()==3) ToggleMode();
                if(w.ToInt32()==4 && voiceKey!=0) voice.Start(voiceKey&255,voiceKey>>8);
            }
            return IntPtr.Zero;
        }
        void Changed() {
            dirty=true;
            saveAt=DateTime.UtcNow.AddMilliseconds(350);
        }
        bool Flush() {
            if(!dirty) return true;
            try {
                store.Save(state);
                dirty=false;
                if(failed) editor.SetNotice("已恢复自动保存");
                failed=false;
                return true;
            } catch(Exception ex) {
                if(!failed) {
                    editor.SetNotice("未保存，请检查磁盘空间和数据目录权限",true);
                    tray.ShowBalloonTip(6000,"时点 · 保存失败",ex.Message,Forms.ToolTipIcon.Error);
                }
                failed=true;
                saveAt=DateTime.UtcNow.AddSeconds(6); return false;
            }
        }
        void DisplayChanged(object sender,EventArgs args) {
            overlay.Dispatcher.BeginInvoke(new Action(()=>{
                if(editor.IsVisible) editor.RefreshSettings();
                else Repaint();
            }));
        }
        void Tick() {
            if(signal.WaitOne(0)) Edit();
            if(dirty && DateTime.UtcNow>=saveAt) Flush();
            var now=DateTime.Now;
            if(refresh.Date!=now.Date || refresh.Hour!=now.Hour || refresh.Minute!=now.Minute) {
                if(!editor.Busy) {
                    refresh=now;
                    var old=state.Today;
                    var changed=state.SelectDay(now);
                    if(changed) {Changed(); Flush();}
                    if(editor.IsVisible) {
                        if(changed) editor.DayChanged(old);
                        else editor.RefreshRows();
                    } else Repaint();
                }
            }
            if(editor.IsVisible) editor.Tick();
            else if(!hidden) {
                if(work!=Ui.Screen(state).WorkingArea) Repaint();
                overlay.Poll(now);
            }
        }
        void Repaint() {
            if(hidden || editor.IsVisible) return;
            work=Ui.Screen(state).WorkingArea;
            overlay.Render(DateTime.Now);
            if(!overlay.IsVisible) overlay.Show();
        }
        void ToggleEditor() {
            if(editor.Busy) return;
            if(editor.IsVisible) Lock(); else Edit();
        }
        void Edit() {
            if(editor.Busy) return;
            if(editor.IsVisible) { editor.Activate(); return; }
            hidden=false;
            overlay.Dismiss();
            editor.Open();
        }
        void Lock() {
            if(!Flush()) return;
            editor.Hide();
            Repaint();
        }
        void ToggleVisibility() {
            if(editor.IsVisible) return;
            hidden=!hidden;
            if(hidden) overlay.Dismiss(); else Repaint();
        }
        void ToggleMode() {
            if(editor.Busy) return;
            state.Compact=!state.Compact;
            Changed();
            if(editor.IsVisible) editor.RefreshSettings();
            else { hidden=false; Repaint(); }
        }
        Slot Active() {
            var now=DateTime.Now;
            return state.Today.Slots().FirstOrDefault(s=>s.HasTask && s.Active(now));
        }
        void ToggleCurrent() {
            if(editor.Busy) return;
            if(editor.IsVisible && editor.Selected!=state.Today) {
                editor.SetNotice(editor.IsHistory?"历史记录仅供查看":"正在编辑未来计划，请点行首圆圈或按 Ctrl+Enter"); return;
            }
            var slot=Active();
            if(slot==null) {
                if(editor.IsVisible) editor.SetNotice("当前时段没有任务");
                else overlay.Hint("时点","当前时段没有任务",2);
                return;
            }
            slot.Entry.Done=!slot.Entry.Done;
            Changed(); Flush();
            if(editor.IsVisible) editor.RefreshRows(); else Repaint();
        }
        void Quit() {
            if(editor.Busy || !Flush()) return;
            editor.Quitting=true;
            Application.Current.Shutdown();
        }
        public void Dispose() {
            timer.Stop();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            voice.Dispose();
            for(int i=1;i<=4;i++) Native.UnregisterHotKey(handle,i);
            tray.Visible=false; tray.Dispose(); menu.Dispose();
            editor.Quitting=true;
            if(Application.Current!=null) { editor.Close(); overlay.Finish(); }
        }
    }
}
