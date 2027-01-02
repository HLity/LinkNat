using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace LinkNat;
public partial class Shell {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int length);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    static bool Set(IntPtr h,int key,int v)=>DwmSetWindowAttribute(h,key,ref v,sizeof(int))==0;
    bool IsSourceInitialized()=>new WindowInteropHelper(this).Handle!=IntPtr.Zero;
    bool Backdrop(Window w,int kind){
        var hwnd=new WindowInteropHelper(w).Handle;
        if(hwnd==IntPtr.Zero||!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return false;
        Set(hwnd,20,light?0:1);
        Set(hwnd,33,2);
        if(SystemParameters.HighContrast||!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)||
           (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1)==0){
            Set(hwnd,38,1);return false;
        }
        if(!Set(hwnd,38,kind))return false;
        HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor=Colors.Transparent;
        return true;
    }
    void ApplyGlass()=>Resources["Glass"]=Backdrop(this,2)?Clear:B("Surface");
    void PreferencesChanged(object sender,UserPreferenceChangedEventArgs args){
        Dispatcher.BeginInvoke(()=>{
            if(!IsLoaded)return;
            Theme();ShowPage(page);
        });
    }
    void RestoreGeometry(){
        if(store.Bounds is {Length:4} r && r.All(double.IsFinite) && r[2]>=MinWidth && r[3]>=MinHeight){
            var candidate=new Rect(r[0],r[1],r[2],r[3]);
            var accessible=Forms.Screen.AllScreens.Any(s=>{
                var wa=s.WorkingArea;
                var dpi=VisualTreeHelper.GetDpi(this);
                var display=new Rect(wa.Left/dpi.DpiScaleX,wa.Top/dpi.DpiScaleY,wa.Width/dpi.DpiScaleX,wa.Height/dpi.DpiScaleY);
                var hit=Rect.Intersect(display,new Rect(candidate.X,candidate.Y,candidate.Width,40));
                return hit.Width>140&&hit.Height>20;
            });
            if(accessible){
                WindowStartupLocation=WindowStartupLocation.Manual;
                Left=r[0];Top=r[1];Width=r[2];Height=r[3];
            }
        }
        if(WindowStartupLocation==WindowStartupLocation.CenterScreen){
            Width=Math.Min(Width,SystemParameters.WorkArea.Width-12);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height-12);
        }
        if(store.Maximized)WindowState=WindowState.Maximized;
    }
    void SaveGeometry(){
        var r=RestoreBounds;
        if(!r.IsEmpty && r.Width>=MinWidth&&r.Height>=MinHeight)
            store.Bounds=new[]{r.X,r.Y,r.Width,r.Height};
        if(WindowState!=WindowState.Minimized)store.Maximized=WindowState==WindowState.Maximized;
        store.Save();
    }
    Window flyout;
    bool quitting,preview;
    void Restore(){
        Show();
        if(WindowState==WindowState.Minimized)WindowState=store.Maximized?WindowState.Maximized:WindowState.Normal;
        Activate();SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }
    void InitTray(){
        tray.Icon=new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/N.ico")).Stream,24,24);
        tray.Text=App.Brand;tray.Visible=!preview;
        tray.MouseClick+=(_,e)=>{
            if(!IsEnabled)return;
            if(pending!=null){Restore();return;}
            if(e.Button==Forms.MouseButtons.Left)Restore();
            if(e.Button==Forms.MouseButtons.Right)OpenTray();
        };
    }
    StackPanel MenuContent(Action dismiss){
        var menu=new StackPanel{Margin=new Thickness(4)};
        void Item(string icon,string text,Action action,bool enabled=true){
            var b=Btn("",()=>{dismiss();action();});
            var g=Glyph(icon,"Ink",16);g.Margin=new Thickness(0,0,13,0);
            b.Content=Horizontal(g,T(text,13));b.Height=34;b.Padding=new Thickness(11,0,0,0);
            b.Background=b.BorderBrush=Clear;b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.IsEnabled=enabled;menu.Children.Add(b);
        }
        void Divide()=>menu.Children.Add(new Border{Background=B("Line"),Height=1,Margin=new Thickness(3,4,3,4)});
        var name=T(P.Name,13,"Ink",true);name.MaxWidth=140;
        var state=new StackPanel{Margin=new Thickness(11,0,0,0)};
        state.Children.Add(name);state.Children.Add(T(busy?"处理中":Active?"运行中":"未启动",12,"Muted"));
        var head=Horizontal(Art("mark",25),state);head.Margin=new Thickness(11,7,6,5);
        menu.Children.Add(head);Divide();
        Item("\uE80F","打开 LinkNat",Restore);
        Item(Active?"\uE71A":"\uE768",Active?"停止网络":"启动网络",()=>{Restore();_=Toggle();},!busy&&Configured);
        Item("\uE8AB","切换网络",()=>{Restore();ShowPage(1);},Editable());
        Divide();
        Item("\uE8C8","复制虚拟地址",()=>Copy(P.Address),Active&&P.Id>0);
        Item("\uE774",P.Listen?"复制公网地址":"复制节点地址",()=>Copy(Endpoint),Endpoint!="");
        Divide();
        Item("\uE713","设置",()=>{Restore();ShowPage(5);});
        Item("\uE946","关于",()=>{Restore();ShowPage(6);});
        Divide();
        Item("\uE8BB","退出 LinkNat",()=>{quitting=true;Close();quitting=false;},!busy);
        return menu;
    }
    void OpenTray(){
        flyout?.Close();
        var menu=new Window{ShowInTaskbar=false,Topmost=true,Width=207,SizeToContent=SizeToContent.Height,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Resources=Resources,
            Background=B("Surface"),FontFamily=FontFamily,FontSize=14,UseLayoutRounding=true};
        flyout=menu;
        WindowChrome.SetWindowChrome(menu,new WindowChrome{CaptionHeight=0,GlassFrameThickness=new Thickness(-1),
            ResizeBorderThickness=new Thickness(0),UseAeroCaptionButtons=false});
        menu.Content=MenuContent(menu.Close);
        var cursor=Forms.Cursor.Position;
        var area=Forms.Screen.FromPoint(cursor).WorkingArea;
        menu.SourceInitialized+=(_,_)=>{if(Backdrop(menu,3))menu.Background=Clear;};
        menu.Loaded+=(_,_)=>{
            var dpi=VisualTreeHelper.GetDpi(menu);
            int width=(int)Math.Ceiling(menu.ActualWidth*dpi.DpiScaleX),height=(int)Math.Ceiling(menu.ActualHeight*dpi.DpiScaleY);
            int x=Math.Min(cursor.X-width/2,area.Right-width-6);
            int y=cursor.Y>area.Top+height?cursor.Y-height-4:cursor.Y+4;
            var hwnd=new WindowInteropHelper(menu).Handle;
            SetWindowPos(hwnd,IntPtr.Zero,Math.Max(area.Left+6,x),Math.Max(area.Top+6,Math.Min(y,area.Bottom-height-6)),0,0,5);
            SetForegroundWindow(hwnd);
        };
        menu.Deactivated+=(_,_)=>{if(menu.IsVisible)menu.Close();};
        menu.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)menu.Close();};
        menu.Closed+=(_,_)=>flyout=null;
        menu.Show();menu.Activate();
    }
    TaskCompletionSource<int> pending;
    bool confirmedExit;
    void CaptureKey(object sender,KeyEventArgs e){
        if(!store.PrintScreen||e.Key!=Key.Snapshot||Keyboard.Modifiers!=ModifierKeys.None)return;
        try{
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-screenclip:"){UseShellExecute=true});
        }catch{Notify("无法打开 Windows 截图工具");}
    }
    async Task<int> Prompt(string heading,string text,string accept,string dismiss="取消",string alternative=null){
        if(pending!=null)return 0;
        var result=pending=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous=Keyboard.FocusedElement;
        PromptHeading.Text=heading;
        PromptDescription.Text=text;
        RememberChoice.Visibility=alternative==null?Visibility.Collapsed:Visibility.Visible;
        RememberChoice.IsChecked=false;
        PromptActions.Children.Clear();
        Button Add(string label,int value){
            var b=Btn(label,()=>result.TrySetResult(value),value==1);
            b.Padding=new Thickness(6,0,6,0);b.Height=34;b.Margin=new Thickness(4,0,4,0);
            PromptActions.Children.Add(b);
            return b;
        }
        var focus=Add(accept,1);
        if(alternative!=null)Add(alternative,2);
        if(dismiss!=null)focus=Add(dismiss,0);
        void Escape(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;result.TrySetResult(0);}
        }
        Workspace.IsEnabled=false;
        Scrim.Visibility=Visibility.Visible;
        PreviewKeyDown+=Escape;
        try{
            if(!IsVisible||WindowState==WindowState.Minimized)Restore();
            focus.Focus();
            return await result.Task;
        }finally{
            PreviewKeyDown-=Escape;
            Scrim.Visibility=Visibility.Collapsed;
            Workspace.IsEnabled=true;
            pending=null;
            if(previous is UIElement el && el.IsVisible)el.Focus();
        }
    }
    async Task ResolveClose(bool ask){
        var answer=await Prompt(ask?"关闭 LinkNat":"退出 LinkNat？",
            Active?"退出程序会停止当前网络。隐藏到托盘可保持连接。":"关闭窗口后，你希望 LinkNat 如何运行？",
            ask?"隐藏到托盘":"退出程序",alternative:ask?"退出程序":null);
        if(answer==0||busy)return;
        if(ask&&RememberChoice.IsChecked==true)store.CloseMode=answer==1?"托盘":"退出";
        if(ask&&answer==1){SaveGeometry();Hide();return;}
        confirmedExit=true;
        try{Close();}finally{confirmedExit=false;}
    }
    void OnClose(object sender,CancelEventArgs e){
        if(!preview){
            if(pending!=null){e.Cancel=true;pending.TrySetResult(0);return;}
            if(busy){e.Cancel=true;return;}
            string choice=quitting||confirmedExit?"退出":store.CloseMode;
            if(choice=="托盘"){
                e.Cancel=true;SaveGeometry();Hide();return;
            }
            if(!confirmedExit&&(choice=="询问"||Active)){
                e.Cancel=true;
                Dispatcher.BeginInvoke(new Action(()=>_=ResolveClose(choice=="询问")));
                return;
            }
            if(Active){
                try{tunnel.Stop();}catch(Exception ex){Error(ex);e.Cancel=true;return;}
            }
            SaveGeometry();
        }
        generation++;ResetMeter();updating?.Cancel();adapter.Dispose();
        timer.Stop();flyout?.Close();tray.Dispose();
        SystemEvents.UserPreferenceChanged-=PreferencesChanged;
    }
    FrameworkElement Choice(string[] values,string selected,Action<string> change){
        var group=Horizontal();
        foreach(string value in values){
            var button=Btn(value,()=>{change(value);store.Save();Theme();ShowPage(5);},value==selected);
            button.Padding=new Thickness(11,4,11,4);
            button.Margin=new Thickness(4,0,0,0);button.MinWidth=64;
            group.Children.Add(button);
        }
        return group;
    }
    FrameworkElement ToggleSwitch(bool on,Action<bool> change){
        var b=Btn("",()=>{change(!on);store.Save();ShowPage(5);});
        b.Background=b.BorderBrush=Clear;b.Padding=new Thickness(1);
        var pill=new Border{Background=on?B("Accent"):Clear,BorderBrush=on?Clear:B("Muted"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Width=40,Height=20,
            Child=new System.Windows.Shapes.Ellipse{Width=12,Height=12,Fill=on?Brushes.White:B("Muted"),
                HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left,Margin=new Thickness(3,0,3,0)}};
        b.Content=Horizontal(T(on?"开   ":"关   ",13,"Muted"),pill);
        return b;
    }
}
