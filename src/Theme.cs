using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace ShiDian {
    static class Ui {
        public const string Mint = "#85E8C8", White = "#F2F5FA", Muted = "#A5AEBF", Dim = "#808DA1",
            Surface = "#1C222E", Edge = "#323B4A", Dark = "#141923";
        public static readonly string[] Colors = {
            "#FFD28B","#FFB18D","#FF9FA7","#FFABD3","#D6AAFF","#B8B5FF","#A4C8FF","#86DDFF",
            "#7DEAE5","#81EDC2","#B6EB97","#E6E898","#FFCE9F","#FFABBE","#D8B6FF","#A2BDFF","#95DAF4"
        };
        public static readonly FontFamily Font = new FontFamily("Segoe UI, Microsoft YaHei UI");
        public static readonly FontFamily Mono = new FontFamily("Consolas, Microsoft YaHei UI");
        public static SolidColorBrush Brush(string color, double alpha=1) {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            b.Opacity = alpha;
            b.Freeze();
            return b;
        }
        public static TextBlock Label(string text, double size=14, string color=White, bool bold=false) {
            return new TextBlock { Text=text, FontSize=size, FontFamily=Font, Foreground=Brush(color),
                FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis };
        }
        public static Border Panel(string color, int radius, int padding=0, string stroke=null) {
            return new Border { Background=Brush(color), CornerRadius=new CornerRadius(radius), Padding=new Thickness(padding),
                BorderBrush=Brush(stroke ?? "Transparent"), BorderThickness=new Thickness(stroke==null?0:1) };
        }
        public static T At<T>(System.Windows.Controls.Panel parent, T child, double left, double top, double width=double.NaN, double height=double.NaN) where T:FrameworkElement {
            child.Margin=new Thickness(left,top,0,0);
            child.VerticalAlignment=VerticalAlignment.Top;
            child.HorizontalAlignment=HorizontalAlignment.Left;
            child.Width=width;
            child.Height=height;
            parent.Children.Add(child);
            return child;
        }
        public static T Center<T>(System.Windows.Controls.Panel parent, T child) where T:FrameworkElement {
            child.VerticalAlignment=VerticalAlignment.Center;
            child.HorizontalAlignment=HorizontalAlignment.Center;
            parent.Children.Add(child);
            return child;
        }
        static readonly ControlTemplate ButtonTemplate=(ControlTemplate)XamlReader.Parse(@"
            <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
              <Grid><Border CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'/>
              <Border Name='hover' CornerRadius='8'/>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>
              <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='hover' Property='Background' Value='#18FFFFFF'/></Trigger>
                <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='hover' Property='BorderBrush' Value='#A3F1DB'/><Setter TargetName='hover' Property='BorderThickness' Value='1'/></Trigger>
                <Trigger Property='IsPressed' Value='True'><Setter TargetName='hover' Property='Background' Value='#24000000'/></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>");
        public static Button Button(string text, Action click, bool primary=false) {
            var b=new Button { Content=text, Template=ButtonTemplate, Cursor=Cursors.Hand,
                Background=Brush(primary?Mint:"#27303E"), BorderThickness=new Thickness(0),
                FontFamily=Font, FontWeight=primary?FontWeights.SemiBold:FontWeights.Normal,
                FontSize=13, Foreground=Brush(primary?"#102D28":White) };
            b.Click += (s,e)=>click();
            return b;
        }
        public static Button CloseButton(Action click) {
            var b=Button("×", click);
            b.Background=Brush("Transparent");
            b.FontSize=21;
            b.Foreground=Brush(Muted);
            return b;
        }
        public static Ellipse Dot(string color, double size) {
            return new Ellipse { Fill=Brush(color), Width=size, Height=size };
        }
        public static TextBox Input() {
            return new TextBox { FontFamily=Font, Background=Brush("#10151E"), Foreground=Brush(White), CaretBrush=Brush(Mint),
                BorderThickness=new Thickness(0), Padding=new Thickness(0), SelectionBrush=Brush(Mint),
                FontSize=14, VerticalContentAlignment=VerticalAlignment.Center };
        }
        public static void Shell(Window window, int width, int height) {
            window.Width=width; window.Height=height;
            window.WindowStyle=WindowStyle.None;
            window.AllowsTransparency=true;
            window.Background=Brush("Transparent");
            window.ResizeMode=ResizeMode.NoResize;
            window.FontFamily=Font;
            window.UseLayoutRounding=true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        }
        public static double Scale(Visual v) {
            var source=PresentationSource.FromVisual(v);
            return source == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
        }
        public static Forms.Screen Screen(State state) {
            foreach (var s in Forms.Screen.AllScreens) if (s.DeviceName==state.Display) return s;
            return Forms.Screen.PrimaryScreen;
        }
        public static string ScreenName(Forms.Screen screen) {
            return "显示器 " + (Array.FindIndex(Forms.Screen.AllScreens, x=>x.DeviceName==screen.DeviceName)+1)
                + (screen.Primary ? "  ·  主屏" : "  ·  副屏");
        }
        public static void Drag(Window window, Grid panel, double width) {
            var area=At(panel,new Border { Background=Brush("Transparent") },0,0,width,54);
            area.MouseLeftButtonDown+=(s,e)=> { if(e.LeftButton==MouseButtonState.Pressed) window.DragMove(); };
        }
        public static void Position(Window w, State state, double x, double y, double padding) {
            var rect=Screen(state).WorkingArea;
            double scale=Scale(w);
            w.Left=rect.Left/scale + padding + (rect.Width/scale-w.Width-padding*2)*x;
            w.Top=rect.Top/scale + padding + (rect.Height/scale-w.Height-padding*2)*y;
        }
    }

    static class Native {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int style);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(System.Drawing.Point p);
        public static void PassThrough(Window w) {
            var handle=new WindowInteropHelper(w).Handle;
            // WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            SetWindowLong(handle,-20,GetWindowLong(handle,-20) | 0x080000A0);
        }
    }
}
