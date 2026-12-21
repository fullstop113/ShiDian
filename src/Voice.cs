using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ShiDian {
    internal sealed class VoiceSession : IDisposable {
        readonly Editor editor;
        readonly State state;
        readonly Action open;
        readonly DispatcherTimer poll=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};
        readonly System.Diagnostics.Stopwatch recorded=new System.Diagnostics.Stopwatch();
        readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
        readonly Glass hint=new Glass();
        readonly TextBlock line=Ui.Label("",14,Ui.Mint,true);
        Window shield;
        ModelSettings config;
        DateTime verified,selected;
        Microphone mic;
        CancellationTokenSource pending;
        int heldKey,heldModifiers;
        bool disposed;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);
        static bool Down(int key) {return GetAsyncKeyState(key)<0;}
        public VoiceSession(Editor editor,State state,Action open) {
            this.editor=editor;this.state=state;this.open=open;
            var frame=Ui.Panel("#F5141A25",12,12,Ui.Edge);
            hint.Content=frame;frame.Child=line;
            hint.Width=450;hint.Height=54;
            line.TextAlignment=TextAlignment.Center;
            poll.Tick+=(s,e)=>Tick();
        }
        void Show(string msg) {
            line.Text=msg;
            if(!hint.IsVisible) {
                new System.Windows.Interop.WindowInteropHelper(hint).EnsureHandle();
                Ui.Position(hint,state,.5,0,22);
                hint.Show();
            }
        }
        void CaptureClick() {
            if(shield!=null) return;
            var w=new Window {ShowInTaskbar=false,Topmost=true,ShowActivated=false,Focusable=false};
            Ui.Shell(w,1,1);
            w.Left=SystemParameters.VirtualScreenLeft;w.Top=SystemParameters.VirtualScreenTop;
            w.Width=SystemParameters.VirtualScreenWidth;w.Height=SystemParameters.VirtualScreenHeight;
            w.Background=Ui.Brush("#000000",.005);
            w.PreviewMouseDown+=(s,e)=>{e.Handled=true; if(mic!=null) Finish(); else Cancel();};
            shield=w;w.Show();
            hint.Topmost=false;hint.Topmost=true;
        }
        internal static bool IsHold(long ms) {return ms>=350;}
        bool checking;
        bool releasedLong;
        void CheckRelease() {
            if(heldKey!=0 && !Hotkeys.Held(heldKey,heldModifiers,Down)) {
                releasedLong=IsHold(elapsed.ElapsedMilliseconds);
                heldKey=0;
            }
        }
        void Tick() {
            if(Down(27)) {Cancel();return;}
            if(checking) {
                CheckRelease();
                if(releasedLong) {Cancel();return;}
                if(heldKey==0) CaptureClick();
                return;
            }
            if(mic==null) return;
            long ms=recorded.ElapsedMilliseconds;
            if(ms>=Microphone.Seconds*1000) {Cancel();Error("录音已超时，未发送。请分段录制。");return;}
            CheckRelease();
            if(releasedLong) {Finish();return;}
            if(heldKey==0) CaptureClick();
            Show("●  录音 "+(ms/1000)+" 秒    ·    "+(heldKey==0?"点击任意位置":"松开按键")+"发送识别    ·    Esc 取消");
        }
        void EndCapture() {
            if(shield!=null) {shield.Close();shield=null;}
            if(mic!=null) {mic.Dispose();mic=null;}
        }
        void Reset() {
            poll.Stop();checking=false;EndCapture();
            if(!disposed) hint.Hide();
            editor.panel.IsEnabled=true;
            editor.Busy=false;editor.CancelVoice=null;
        }
        void Cancel() {
            if(pending!=null) {pending.Cancel();return;}
            Reset();
        }
        void Error(string message) {
            if(!disposed) MessageBox.Show(message,"时点 · 语音待办",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        public async void Start(int key,int modifiers=0) {
            if(disposed || editor.Busy) return;
            if(editor.IsVisible && editor.IsHistory) {
                editor.SetNotice("历史记录仅供查看，请切换到今天或以后再录音");
                return;
            }
            try {if(config==null) config=ModelSettings.Load();} catch {config=null;}
            if(config==null) {Configure();return;}
            selected=(editor.IsVisible?editor.Selected:state.Today).CalendarDate;
            editor.Busy=true;editor.CancelVoice=Cancel;
            editor.panel.IsEnabled=false;
            heldKey=key;heldModifiers=modifiers;releasedLong=false;elapsed.Restart();poll.Start();
            try {
                if(DateTime.UtcNow>=verified) {
                    checking=true;pending=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    Show("正在检查 DeepSeek 账户，请等录音提示出现再说话");
                    try {
                        await ModelClient.Verify(config,pending.Token);
                        if(pending.IsCancellationRequested || disposed) {Reset();return;}
                        verified=DateTime.UtcNow.AddMinutes(5);
                    } finally {pending.Dispose();pending=null;}
                    checking=false;
                    CheckRelease();
                    if(releasedLong) {Reset();return;}
                }
                mic=new Microphone();recorded.Restart();
                if(heldKey==0) CaptureClick();
                Tick();
            } catch(UnauthorizedAccessException) {Reset();config=null;Configure();}
              catch(OperationCanceledException) {Reset();if(!releasedLong && !Down(27)) editor.SetNotice("验证已取消或超时，请重试。");}
              catch(FormatException ex) {Reset();Error(ex.Message);}
              catch(System.Net.Http.HttpRequestException) {Reset();Error("未能连接 DeepSeek，无法验证密钥。请检查网络和代理设置。");}
              catch(Exception) {Reset();Error("无法开始录音，请检查网络、默认麦克风和系统麦克风权限。");}
        }
        async void Finish() {
            if(mic==null || pending!=null) return;
            pending=new CancellationTokenSource();
            try {
                var audio=mic.Finish();EndCapture();
                Show("正在识别语音    ·    Esc 取消");
                var token=pending.Token;
                var text=await ModelClient.Transcribe(config,audio,token);
                token.ThrowIfCancellationRequested();
                Show("Flash 正在整理待办    ·    Esc 取消");
                var calls=await ModelClient.Request(config,text,selected,DateTime.Now,token);
                token.ThrowIfCancellationRequested();
                var draft=new Draft(state,selected,calls);
                Reset();open();
                editor.Review(text,draft);
            } catch(UnauthorizedAccessException) {Reset();config=null;verified=DateTime.MinValue;Configure();}
              catch(OperationCanceledException) {Reset();if(!pending.IsCancellationRequested) Error("请求超时，请重试。");}
              catch(FormatException ex) {Reset();Error(ex.Message);}
              catch(Exception) {Reset();Error("录音或解析失败，请检查麦克风和网络。未修改日程。");}
            finally {pending.Dispose();pending=null;}
        }
        public void Dispose() {
            disposed=true;poll.Stop();if(pending!=null) pending.Cancel();EndCapture();hint.Close();
        }
        static Grid Setup(Window w,Window owner,string title,int height) {
            w.Owner=owner;
            w.Title=title;
            w.ShowInTaskbar=false;
            w.WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            Ui.Shell(w,568,height);
            var frame=Ui.Panel(Ui.Dark,16,0,"#404959");
            var panel=new Grid {Width=566,Height=height-2};
            frame.Child=new Viewbox {Child=panel};
            w.Content=frame;
            double scale=Math.Min(1,Math.Min((SystemParameters.WorkArea.Height-20)/height,(SystemParameters.WorkArea.Width-20)/568));
            w.Width=568*scale;w.Height=height*scale;
            Ui.At(panel,Ui.Label(title,18,Ui.White,true),23,21);
            Ui.Drag(w,panel,510);
            Ui.At(panel,Ui.CloseButton(w.Close),518,15,32,32);
            w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape) {e.Handled=true; w.Close();}};
            return panel;
        }
        public void Configure() {
            if(editor.Busy || disposed) return;
            editor.Busy=true;
            var w=new Window();
            var root=Setup(w,editor.IsVisible?editor:null,"DeepSeek 语音设置",308);
            Ui.At(root,Ui.Label("DeepSeek API Key    ·    语音识别与 Flash 共用",14,Ui.White,true),23,66);
            var secret=new PasswordBox {Background=Ui.Brush("#10151E"),Foreground=Ui.Brush(Ui.White),
                BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,FontSize=15};
            var holder=Ui.At(root,Ui.Panel("#10151E",8,0,Ui.Edge),23,102,520,40);
            holder.Padding=new Thickness(10,1,10,1);holder.Child=secret;
            var tips=Ui.At(root,Ui.Label("验证账户可用后才加密保存。结束录音会发送音频和转写文字至 DeepSeek，\n识别与解析可能产生费用。按 Esc 可取消录音。",13,Ui.Muted),23,156,520,68);
            tips.TextWrapping=TextWrapping.Wrap;
            var cancel=new CancellationTokenSource();
            var clear=Ui.At(root,Ui.Button("清除密钥",()=>{
                if(MessageBox.Show(w,"清除本机保存的 DeepSeek 密钥？","时点",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                try {ModelSettings.Forget();config=null;verified=DateTime.MinValue;w.Close();}
                catch {tips.Text="无法清除本机配置。";}
            }),23,244,105,40);
            var save=Ui.At(root,Ui.Button("验证并保存",()=>{}),393,244,150,40);
            save.IsDefault=true;
            w.Loaded+=(s,e)=>secret.Focus();
            w.Closed+=(s,e)=>cancel.Cancel();
            save.Click+=async (s,e)=>{
                var candidate=new ModelSettings{Key=secret.Password.Trim()};
                save.IsEnabled=clear.IsEnabled=secret.IsEnabled=false;
                tips.Text="正在验证账户…";tips.Foreground=Ui.Brush(Ui.Mint);
                try {
                    await ModelClient.Verify(candidate,cancel.Token);
                    if(cancel.IsCancellationRequested) return;
                    try {candidate.Save();}
                    catch(System.Security.Cryptography.CryptographicException) {tips.Text="验证通过，但 Windows 用户加密失败。请检查登录账户。";return;}
                    catch(Exception) {tips.Text="验证通过，但无法保存文件。请检查本地 ShiDianTodo 目录权限及磁盘空间。";return;}
                    config=candidate;verified=DateTime.UtcNow.AddMinutes(5);
                    w.Close();editor.SetNotice("验证通过，点击语音待办或按快捷键开始录音");
                    if(!editor.IsVisible) {
                        Show("验证通过，请再次按语音快捷键开始录音");
                        await System.Threading.Tasks.Task.Delay(2200);
                        if(!disposed && !editor.Busy) hint.Hide();
                    }
                } catch(UnauthorizedAccessException) {tips.Text="DeepSeek 未接受密钥 (401)，请核对是否完整复制了有效的 API Key。";}
                  catch(OperationCanceledException) {tips.Text="验证超时或已取消，密钥未保存。";}
                  catch(System.Net.Http.HttpRequestException) {tips.Text="未能连接 DeepSeek。请检查网络、系统时间及代理设置。";}
                  catch(FormatException ex) {tips.Text=ex.Message;}
                  catch {tips.Text="无法完成账户验证，请稍后重试。";}
                finally {
                    tips.Foreground=Ui.Brush("#FFB499");
                    save.IsEnabled=clear.IsEnabled=secret.IsEnabled=true;
                }
            };
            try {w.ShowDialog();} finally {editor.Busy=false;cancel.Dispose();}
        }
    }
}
