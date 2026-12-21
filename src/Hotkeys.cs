using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ShiDian {
    internal sealed class Hotkeys : Window {
        internal static readonly string[] Names={"编辑 / 锁定","完成 / 撤销","切换大小版","语音待办"};
        static readonly int[] Masks={2,1,4};
        static readonly string[] Modifiers={"Ctrl","Alt","Shift"};
        int recording=-1;
        readonly Button[] keys=new Button[4];
        readonly TextBlock note;
        readonly int[] values;
        readonly Button save;
        readonly CheckBox consent;
        readonly Func<int,bool> unavailable;
        const string Yellow="#FFD479";
        const string Red="#FFAB9B";
        internal static string Risk(int value) {
            int k=value&255;
            if((value>>8)==4 && k>=65 && k<=90)
                return "输入大写字母 "+(char)k+" 时可能触发此操作，导致字母无法输入。";
            if((value>>8)==4 && k>=48 && k<=57)
                return "输入数字键 "+(char)k+" 上的符号时可能触发此操作，导致符号无法输入。";
            if((value>>8)==2) {
                const string letters="ACVXZYSFPNTW";
                var actions=new[]{"全选","复制","粘贴","剪切","撤销","重做","保存","查找","打印","新建","新建标签页","关闭标签页"};
                int index=letters.IndexOf((char)k);
                if(index>=0) return "其他软件常用此组合执行「"+actions[index]+"」，启用后可能会被时点拦截。";
            }
            return null;
        }
        // High byte: Win32 MOD_* mask. Low byte: virtual key. Zero disables one action.
        internal static int[] Preset(string layout) {
            if(layout=="Off") return new int[4];
            return (layout=="123"?"1234":"QWEV").Select(c=>256+(int)c).ToArray();
        }
        static bool Supported(int k) {
            return (k>=65 && k<=90) || (k>=48 && k<=57) || (k>=112 && k<=122);
        }
        internal static bool Valid(int[] values) {
            if(values==null || values.Length!=4) return false;
            var enabled=values.Where(v=>v!=0).ToArray();
            return enabled.Distinct().Count()==enabled.Length && enabled.All(v=>Supported(v&255)
                && v>=256 && v<2048 && v!=0x173);
        }
        internal static bool Held(int key,int mods,Func<int,bool> down) {
            return down(key) && ((mods&1)==0 || down(18)) && ((mods&2)==0 || down(17)) && ((mods&4)==0 || down(16));
        }
        internal static bool Register(IntPtr window,int id,int v) {
            return v!=0 && Native.RegisterHotKey(window,id,(uint)(0x4000|(v>>8)),(uint)(v&255));
        }
        internal static int Conflict(IntPtr window,int[] values,int[] active) {
            for(int i=0;i<4;i++) {
                if(values[i]==0 || active.Contains(values[i])) continue;
                if(!Register(window,80,values[i])) return i;
                Native.UnregisterHotKey(window,80);
            }
            return -1;
        }
        static string MainKey(int k) {return k>=112?"F"+(k-111):((char)k).ToString();}
        internal static string Label(int v) {
            if(v==0) return "";
            return Prefix(v>>8)+MainKey(v&255);
        }
        static string Prefix(int mask) {
            return string.Concat(Enumerable.Range(0,3).Where(i=>(mask&Masks[i])!=0).Select(i=>Modifiers[i]+"+"));
        }
        internal Hotkeys(Window owner,int[] initial,Func<int[],string> commit,Func<int,bool> blocked) {
            unavailable=blocked;
            values=(int[])initial.Clone();
            Title="自定义快捷键";Owner=owner;
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            ShowInTaskbar=false;
            Ui.Shell(this,522,435);
            var frame=Ui.Panel(Ui.Dark,16,0,Ui.Edge);
            var root=new Grid();
            frame.Child=root;Content=frame;
            Ui.At(root,Ui.Label(Title,18,Ui.White,true),22,19);
            Ui.Drag(this,root,464);
            Ui.At(root,Ui.CloseButton(Close),470,13,33,33);
            Ui.At(root,Ui.Label("点击要修改的快捷键，然后直接按下新的组合。",13,Ui.Muted),22,57);
            PreviewKeyDown+=(s,e)=>{
                if(recording<0) {
                    if(e.Key==Key.Escape) {e.Handled=true;Close();}
                    return;
                }
                e.Handled=true;
                if(e.IsRepeat) return;
                var key=e.Key==Key.System?e.SystemKey:e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key;
                Capture(key,Keyboard.Modifiers);
            };
            PreviewKeyUp+=(s,e)=>{
                if(recording<0) return;
                e.Handled=true;
                ShowModifiers(Keyboard.Modifiers);
            };
            Deactivated+=(s,e)=>StopRecording();
            for(int i=0;i<4;i++) {
                int row=i,y=93+49*i;
                Ui.At(root,Ui.Label(Names[i],14),23,y+7);
                keys[i]=Ui.At(root,Ui.Button("",()=>BeginRecording(row)),136,y,285,35);
                keys[i].FontWeight=FontWeights.SemiBold;
                keys[i].ToolTip="点击后按下新组合，Esc 取消本次录入";
                keys[i].LostKeyboardFocus+=(s,e)=>{if(recording==row) StopRecording();};
                var off=Ui.At(root,Ui.Button("停用",()=>{recording=-1;values[row]=0;Refresh();}),430,y,68,35);
                off.ToolTip="停用这一项全局快捷键";
            }
            note=Ui.At(root,Ui.Label("",12,Ui.Muted),23,289,477,37);
            note.TextWrapping=TextWrapping.Wrap;
            consent=Ui.At(root,new CheckBox {Content="我了解黄色快捷键可能影响其他软件，仍要启用",Foreground=Ui.Brush(Yellow),
                FontFamily=Ui.Font,FontSize=13,Cursor=Cursors.Hand},23,335,478,26);
            consent.Click+=(s,e)=>Refresh(false);
            Ui.At(root,Ui.Button("恢复默认",()=>{recording=-1;Preset("QWE").CopyTo(values,0);Refresh();}),22,376,106,38);
            Ui.At(root,Ui.Button("取消",Close),284,376,88,38);
            save=Ui.At(root,Ui.Button("保存并启用",()=>{
                Refresh(false);
                if(!save.IsEnabled) return;
                var error=commit((int[])values.Clone());
                if(error==null) Close();else {Refresh();Warn(error);}
            },true),381,376,117,38);
            Refresh();
        }
        void Warn(string text) {note.Foreground=Ui.Brush("#FFB499");note.Text=text;}
        void BeginRecording(int row) {
            keys[row].Focus();
            recording=row;
            Refresh();
        }
        void StopRecording() {
            if(recording<0) return;
            recording=-1;
            Refresh();
        }
        void ShowModifiers(ModifierKeys mods) {
            var prefix=Prefix((int)mods&7);
            keys[recording].Content=prefix.Length==0?"请按下快捷键…":prefix+"…";
        }
        internal void Capture(Key key,ModifierKeys mods) {
            if(recording<0) return;
            if(key==Key.Escape) {StopRecording();return;}
            if(key==Key.LeftCtrl || key==Key.RightCtrl || key==Key.LeftAlt || key==Key.RightAlt ||
                key==Key.LeftShift || key==Key.RightShift) {
                ShowModifiers(mods);
                return;
            }
            int k=KeyInterop.VirtualKeyFromKey(key);
            int value=((int)mods<<8)|k;
            if((mods&ModifierKeys.Windows)!=0) {Warn("Windows 键组合可能触发系统功能，时点不支持录入。");return;}
            if(!Supported(k)) {
                Warn("请用 Ctrl、Alt 或 Shift 搭配字母、数字或 F1–F11。Esc 取消录入。");
                return;
            }
            if(value==0x173) {Warn("Alt+F4 用于关闭窗口，请更换组合。");return;}
            if(mods==ModifierKeys.None) {
                Warn("单键可能拦截正常输入，请同时按住 Ctrl、Alt 或 Shift。Esc 取消录入。");
                return;
            }
            values[recording]=value;
            StopRecording();
        }
        void Refresh(bool reset=true) {
            if(reset) consent.IsChecked=false;
            string error=null,warning=null;
            int risks=0;
            for(int i=0;i<4;i++) {
                bool listening=recording==i;
                int v=values[i];
                string issue=null;
                if(v!=0 && !listening) {
                    if(values.Count(x=>x==v)>1)
                        issue=Label(v)+" 重复用于"+string.Join("、",Names.Where((n,j)=>values[j]==v))+"，请修改其中一项。";
                    else if(recording<0 && unavailable(v))
                        issue=Names[i]+" 的 "+Label(v)+" 已被占用或由系统保留，请更换组合或释放后重试。";
                }
                string risk=listening?null:Risk(v);
                if(issue!=null) error=error??issue;
                else if(risk!=null) { risks++;warning=warning??(Label(v)+"  ·  "+risk); }
                var field=keys[i];
                string color=listening?Ui.Mint:issue!=null?Red:risk!=null?Yellow:null;
                field.Background=Ui.Brush(listening?"#203834":issue!=null?"#3C262A":risk!=null?"#362F20":Ui.Surface);
                field.BorderBrush=Ui.Brush(color??Ui.Edge);
                field.BorderThickness=new Thickness(1);
                if(!listening && color!=null) field.BorderThickness=new Thickness(2);
                field.Foreground=Ui.Brush(color??(v==0?Ui.Dim:Ui.White));
                field.Content=listening?"请按下快捷键…":v==0?"已停用":Label(v)+(issue!=null?"     !  不可用":risk!=null?"     ⚠  有风险":"");
                field.ToolTip=issue??risk??"点击后按下新组合，Esc 取消本次录入";
                ToolTipService.SetInitialShowDelay(field,200);
            }
            consent.Visibility=recording<0 && risks>0 && error==null?Visibility.Visible:Visibility.Collapsed;
            save.IsEnabled=recording<0 && Valid(values) && error==null && (risks==0 || consent.IsChecked==true);
            note.Foreground=Ui.Brush(Ui.Muted);
            if(recording>=0) note.Text="按住 Ctrl、Alt 或 Shift，再按字母、数字或 F1–F11。Esc 取消本次录入。";
            else if(error!=null) Warn(error);
            else if(risks>0) {
                note.Foreground=Ui.Brush(Yellow);
                note.Text=risks==1?warning:"有 "+risks+" 个组合可能影响输入或其他软件的操作。悬停在黄色快捷键上查看各自的原因。";
            } else note.Text="全局快捷键在其他软件中也生效。保存时将检查系统占用。";
        }
    }
}
