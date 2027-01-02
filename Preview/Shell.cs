using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Path=System.IO.Path;
using Task=System.Threading.Tasks.Task;

namespace LinkNat;
public class App : Application {
#if LITE
    public static readonly bool Lite=true;
    public const string Brand="LinkNat Lite";
#else
    public static readonly bool Lite=false;
    public const string Brand="LinkNat";
#endif
    [STAThread]
    public static void Main(string[] args) {
        var mutexName=@"Local\LinkNat_Preview_01";
#if DEBUG
        if(args.Contains("--preview-check"))mutexName+="_Preview";
#endif
        using var mutex=new System.Threading.Mutex(true,mutexName,out var first);
        if(!first){MessageBox.Show("LinkNat 已在运行，请从托盘打开。");return;}
        try {
            var app=new App();
            app.DispatcherUnhandledException+=(_,e)=>{MessageBox.Show(e.Exception.Message,"LinkNat");e.Handled=true;};
            var shell=new Shell(args);
            app.Run(shell);
            if(shell.Installer!=null){
                mutex.ReleaseMutex();
                mutex.Dispose();
                Process.Start(new ProcessStartInfo(shell.Installer,"/SP- /SILENT /NORESTART"){UseShellExecute=false});
            }
        } catch(Exception ex) {MessageBox.Show(ex.GetBaseException().Message,"LinkNat");}
    }
}

public partial class Shell : Window {
    readonly Store store;
    Profile P=>store.Current();
    readonly Tunnel tunnel=new();
    readonly Forms.NotifyIcon tray=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    readonly List<string> logs=new();
    bool Configured=>store.Profiles.Count>0;
    readonly Dictionary<int,List<long>> history=new();
    WrapPanel legend;
    readonly string[] titles={"网络概览","我的网络","成员管理","网络诊断","运行日志","设置","关于"};
    readonly string[] icons={"home","globe","people","wrench_screwdriver","clipboard_text_edit","settings","mark"};
    int page;
    bool busy,sampling;
    long rx,tx;
    DateTime last;
    TextBlock address,down,up,chartNote,memberState;
    Canvas chart;
    StackPanel rows;
    Button copyEndpoint;
    bool Active=>tunnel.Running;
    TextBlock udpAddress,syncLabel;
    Button copyUdp;
    string TcpAddress=>P.Listen?tunnel.Tcp:P.Endpoint;
    string UdpAddress=>P.Listen?tunnel.Udp:P.Udp;
    string Endpoint=>P.Listen?tunnel.Endpoint:P.Dual?"TCP "+TcpAddress+"\nUDP "+UdpAddress:P.Target;
    static readonly Brush Clear=Brushes.Transparent;
    Brush B(string id)=>(Brush)Resources[id];
    static SolidColorBrush Hex(string h)=>new((Color)ColorConverter.ConvertFromString(h));
    bool light;
    void Theme(){
        light=store.ThemeMode switch {"浅色"=>true,"深色"=>false,_=>(int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)!=0};
        void Set(string id,string a,string b)=>Resources[id]=Hex(light?a:b);
        Set("Surface","#F3F3F3","#202020"); Set("Nav","#10000000","#12FFFFFF"); Set("Card","#BCFFFFFF","#B7323232");
        Set("DialogFill","#FFFFFF","#2B2B2B");
        Set("Line","#14000000","#20FFFFFF"); Set("Ink","#1B1B1B","#F4F4F4"); Set("Muted","#606060","#C8C8C8");
        Set("Good","#087D60","#58DFB0"); Set("Warn","#AA5511","#FFC687");
        var accent=Hex(store.Accent).Color;
        double bright=.299*accent.R+.587*accent.G+.114*accent.B;
        Resources["Accent"]=new SolidColorBrush(accent);
        Resources["OnAccent"]=bright>150?Brushes.Black:Brushes.White;
        byte Mix(byte channel)=>(byte)(light&&bright>150?channel*.58:!light&&bright<155?channel*.55+114:channel);
        Resources["Link"]=new SolidColorBrush(Color.FromRgb(Mix(accent.R),Mix(accent.G),Mix(accent.B)));
        Resources["Tint"]=new SolidColorBrush(Color.FromArgb((byte)(light?20:50),accent.R,accent.G,accent.B));
        Resources["Glass"]=B("Surface");
        if(IsSourceInitialized())ApplyGlass();
    }
    public Shell(string[] args) {
#if DEBUG
        if(args.Contains("--preview-check")&&args.Contains("--offline-check")){
            store=new Store();
            Directory.CreateDirectory(Store.Data);
        }else
#endif
        store=Store.Load();
        InitializeComponent();
        Title=App.Brand;
        if(App.Lite){MinWidth=540;Width=580;Height=570;}
        preview=false;
#if DEBUG
        preview=args.Contains("--preview-check");
#endif
        Theme();
        if(!preview)RestoreGeometry();
        SourceInitialized+=(_,_)=>ApplyGlass();
        SizeChanged+=(_,_)=>{if(!App.Lite&&Compact!=Rail.Width.Value.Equals(58d))RebuildNavigation();};
        var mini=IconButton("\uE921","最小化",()=>WindowState=WindowState.Minimized);
        var max=IconButton("\uE922","最大化或还原",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        var close=IconButton("\uE8BB","关闭",Close);
        foreach(var b in new[]{mini,max,close}){b.Width=47;b.Height=39;b.FontSize=12;Caption.Children.Add(b);}
        StateChanged+=(_,_)=>{
            Frame.Margin=new Thickness(WindowState==WindowState.Maximized?7:0);
            max.Content=WindowState==WindowState.Maximized?"\uE923":"\uE922";
            if(WindowState==WindowState.Minimized&&store.MinimizeToTray)Hide();
        };
        InitTray();
        EventManager.RegisterClassHandler(typeof(Window),System.Windows.Input.Keyboard.PreviewKeyUpEvent,new System.Windows.Input.KeyEventHandler(CaptureKey),true);
        Closing+=OnClose;
        Closed+=(_,_)=>Installer=requestedInstaller;
        toastTimer.Tick+=(_,_)=>{Toast.Visibility=Visibility.Collapsed;toastTimer.Stop();};
        var quit=preview?null:new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\LinkNat_InstallExit_01");
        Closed+=(_,_)=>quit?.Dispose();
        bool installing=false;
        timer.Tick+=async (_,_)=>{
            if(installing||quit?.WaitOne(0)==true){
                installing=true;
                if(pending!=null){pending.TrySetResult(0);return;}
                if(!busy){confirmedExit=true;Close();}
                return;
            }
            await Sample();
        };
        Log(Configured?"已载入网络："+P.Name:"尚未配置网络");
        ShowPage(0);
        timer.Start();
        SystemEvents.UserPreferenceChanged+=PreferencesChanged;
#if DEBUG
        if(preview)ContentRendered+=PreviewCheck;
#endif
    }
    void Log(string text){logs.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"   "+text);if(logs.Count>200)logs.RemoveAt(200);}
    void Notify(string text){ToastText.Text=text;Toast.Visibility=Visibility.Visible;toastTimer.Stop();toastTimer.Start();}
    int copyRequest;
    async void Copy(string value){
        if(string.IsNullOrWhiteSpace(value))return;
        int request=++copyRequest;
        try{
            // Keep retries on the UI's STA without blocking it during clipboard contention.
            var data=new Forms.DataObject(Forms.DataFormats.UnicodeText,value);
            for(int i=0;request==copyRequest&&IsLoaded;i++){
                try{
                    Forms.Clipboard.SetDataObject(data,true,0,0);
                    Notify("已复制到剪贴板");
                    return;
                }catch(System.Runtime.InteropServices.ExternalException ex) when(ex.HResult==unchecked((int)0x800401D0)){
                    if(i==6){ManualCopy(value);return;}
                    await Task.Delay(50*(i+1));
                }
            }
        }catch(Exception ex){Error(ex);}
    }
    void ManualCopy(string value){
        if(!IsVisible)Restore();
        var dlg=Dialog("剪贴板正被占用",out var form);
        var hint=T("稍后可重试，或选中下方内容按 Ctrl+C 复制。",13,"Muted");
        hint.Margin=new Thickness(0,12,0,10);form.Children.Add(hint);
        var field=new TextBox{Text=value,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
            MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        form.Children.Add(field);
        dlg.ContentRendered+=(_,_)=>{field.Focus();field.SelectAll();};
        var close=Btn("关闭",dlg.Close);close.IsCancel=true;
        var retry=Btn("重新复制",()=>dlg.DialogResult=true,true);
        retry.Margin=new Thickness(8,0,0,0);retry.IsDefault=true;
        var buttons=Horizontal(close,retry);buttons.HorizontalAlignment=HorizontalAlignment.Right;
        buttons.Margin=new Thickness(0,16,0,0);form.Children.Add(buttons);
        if(dlg.ShowDialog()==true)Copy(value);
    }
    void Error(Exception ex){
        Log(ex.Message);
        if(!IsVisible)Restore();
        if(pending!=null){Notify(ex.Message);return;}
        _=Prompt("操作未完成",ex.Message,"知道了",dismiss:null);
    }
    TextBlock T(string s,double size=14,string color="Ink",bool bold=false)=>new(){
        Text=s,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    TextBlock Glyph(string s,string color="Muted",int size=17){
        var t=T(s,size,color);t.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");return t;
    }
    static StackPanel Horizontal(params UIElement[] items){
        var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(var i in items)p.Children.Add(i);return p;
    }
    static Grid Columns(double[] weights,params UIElement[] items){
        var g=new Grid();
        for(int i=0;i<items.Length;i++){
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=weights[i]>0?new GridLength(weights[i],GridUnitType.Star):GridLength.Auto});
            Grid.SetColumn(items[i],i);g.Children.Add(items[i]);
        }
        return g;
    }
    Button Btn(string label,Action action,bool primary=false,string glyph=null){
        var b=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Center};
        if(primary){b.Background=B("Accent");b.Foreground=B("OnAccent");b.BorderBrush=Clear;}
        if(glyph!=null){
            var i=Glyph(glyph,primary?"OnAccent":"Ink",14);i.Margin=new Thickness(0,1,9,0);
            b.Content=Horizontal(i,T(label,14,primary?"OnAccent":"Ink"));
        }
        b.Click+=(_,_)=>{try{action();}catch(Exception e){Error(e);}};
        return b;
    }
    Button IconButton(string glyph,string tip,Action action){
        var b=Btn(glyph,action);b.Background=b.BorderBrush=Clear;b.Padding=new Thickness(0);b.Width=34;
        b.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");b.ToolTip=tip;b.FontSize=16;return b;
    }
    Border Card(UIElement el,int padding=16)=>new(){BorderBrush=B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(5),Child=el,Background=B("Card"),Padding=new Thickness(padding)};
    void Section(string text){var t=T(text,14,"Ink",true);t.Margin=new Thickness(0,19,0,8);Body.Children.Add(t);}
    Border Badge(string s)=>new(){Child=T(s,12,"Link"),Background=B("Tint"),CornerRadius=new CornerRadius(4),
        Padding=new Thickness(8,3,8,3),VerticalAlignment=VerticalAlignment.Center};
    Border Line()=>new(){Background=B("Line"),Height=1,Margin=new Thickness(0,15,0,15)};
    void ShowPage(int index){
        var changed=page!=index;
        page=index;Body.Children.Clear();Commands.Children.Clear();
        if(changed)Scroller.ScrollToTop();
        Heading.Text=titles[page];
        RebuildNavigation();
        switch(index){
            case 0: Overview();break;
            case 1: Profiles();break;
            case 2: Members();break;
            case 3: Diagnostics();break;
            case 5: Settings();break;
            case 6: About();break;
        }
        if(changed&&SystemParameters.ClientAreaAnimation)Body.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(150)));
    }
    bool Compact=>store.Collapsed||ActualWidth is >0 and <840;
    Image Art(string name,int size){
        var image=new Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/Art/{name}.png")),Height=size,Width=size};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    void RebuildNavigation(){
        NavItems.Children.Clear();
        Rail.Width=new GridLength(App.Lite?0:Compact?58:222);
        if(App.Lite){
            NavItems.Visibility=Visibility.Collapsed;
            Commands.Children.Add(IconButton(page==0?"\uE713":"\uE72B",page==0?"设置":"返回首页",()=>ShowPage(page==0?5:0)));
            return;
        }
        var fold=IconButton("\uE700",Compact?"展开导航":"收起导航",()=>{
            if(ActualWidth<840)Width=Math.Min(960,SystemParameters.WorkArea.Width-10);
            store.Collapsed=!Compact;store.Save();RebuildNavigation();
        });
        fold.HorizontalAlignment=HorizontalAlignment.Left;fold.Width=44;fold.Margin=new Thickness(0,0,0,6);NavItems.Children.Add(fold);
        for(int j=0;j<titles.Length;j++){
            if(j==4)continue;
            int i=j;
            var nav=Btn("",()=>ShowPage(i));nav.Background=i==page?B("Nav"):Clear;nav.BorderBrush=Clear;
            nav.Height=40;nav.HorizontalContentAlignment=HorizontalAlignment.Left;nav.Padding=new Thickness(0);
            var bar=new Border{Background=i==page?B("Link"):Clear,Width=3,Height=17,CornerRadius=new CornerRadius(2)};
            var icon=Art(icons[i],20);icon.Margin=new Thickness(9,0,Compact?0:14,0);
            nav.Content=Compact?Horizontal(bar,icon):Horizontal(bar,icon,T(titles[i]));
            if(Compact)nav.ToolTip=titles[i];
            System.Windows.Automation.AutomationProperties.SetName(nav,titles[i]);
            nav.Margin=new Thickness(0,1,0,1);
            NavItems.Children.Add(nav);
        }
    }
    void Overview(){
        if(!Configured){Profiles();return;}
        var run=Btn(busy?"处理中…":Active?"停止网络":"启动网络",()=>_=Toggle(),!Active,Active?"\uE71A":"\uE768");
        run.IsEnabled=!busy;
        var p=new StackPanel();
        var logo=Art("globe",36);
        var title=T(P.Name,16,"Ink",true);title.MaxWidth=App.Lite?116:182;title.Margin=new Thickness(0,0,10,0);title.ToolTip=P.Name;
        var info=new StackPanel{Margin=new Thickness(14,0,0,0)};
        info.Children.Add(title);
        var sub=stateText=T("",12,"Muted");sub.Margin=new Thickness(0,3,0,0);info.Children.Add(sub);
        var change=Btn("切换网络",()=>ShowPage(1));change.Margin=new Thickness(0,0,8,0);
        Body.Children.Add(Card(Columns(new double[]{1,0,0},Horizontal(logo,info),change,run)));
        var ip=ipText=T(P.Address);var own=Horizontal(ip,IconButton("\uE8C8","复制虚拟地址",()=>{if(P.Id>0)Copy(P.Address);}));
        SettingRow("\uE968","虚拟地址",own);
        SettingRow("\uE774","传输协议",ProtocolButtons(P.ProtocolLabel,x=>_=SwitchProtocol(x)));
        if(!App.Lite)Section("网络活动");
        var activity=new StackPanel();
        up=T("",17);down=T("",17);
        activity.Children.Add(Columns(new double[]{1,1},Metric("\uE74A","上传速率",up),Metric("\uE74B","下载速率",down)));
        chart=new Canvas{Height=77,ClipToBounds=true,Margin=new Thickness(0,10,0,0)};
        chart.SizeChanged+=(_,_)=>Draw();activity.Children.Add(chart);
        chartNote=T("",12,"Muted");
        activity.Children.Add(Columns(new double[]{1,0},chartNote,T("最近 60 秒",12,"Muted")));
        legend=new WrapPanel();activity.Children.Add(legend);
        if(!Active){chart.Visibility=Visibility.Collapsed;activity.Children[2].Visibility=Visibility.Collapsed;}
        if(!App.Lite)Body.Children.Add(Card(activity,15));
        memberState=T("",12,"Muted");
        var header=Columns(new double[]{1,0,0},T("网络成员",14,"Ink",true),memberState,IconButton("\uE72A","管理成员",()=>ShowPage(2)));
        header.Margin=new Thickness(0,13,0,5);Body.Children.Add(header);
        rows=new StackPanel();Body.Children.Add(Card(rows,0));
        UpdateReadings();
    }
    void SettingRow(string symbol,string label,UIElement child){
        var i=Glyph(symbol,"Ink",18);i.Margin=new Thickness(0,0,15,0);
        var row=Card(Columns(new double[]{1,0},Horizontal(i,T(label)),child));
        row.Margin=new Thickness(0,4,0,0);row.Padding=new Thickness(17,9,14,9);row.MinHeight=56;
        Body.Children.Add(row);
    }
    StackPanel Metric(string symbol,string label,TextBlock value){
        var p=new StackPanel();var i=Glyph(symbol,"Link",14);i.Margin=new Thickness(0,0,7,0);
        p.Children.Add(Horizontal(i,T(label,13,"Muted")));value.Margin=new Thickness(0,5,0,0);
        p.Children.Add(value);return p;
    }
    void Draw(){
        if(page!=0||chart==null)return;
        chart.Children.Clear();
        double w=chart.ActualWidth,h=chart.Height;
        if(w<1)return;
        for(int i=0;i<3;i++)chart.Children.Add(new Line{X2=w,Y1=5+30*i,Y2=5+30*i,Stroke=B("Line"),StrokeDashArray=new DoubleCollection{3,4}});
        legend.Children.Clear();
        var members=P.Peers.OrderBy(m=>m.Id).ToArray();
        var samples=history.Values.SelectMany(x=>x).Where(x=>x>=0).ToArray();
        double max=Math.Max(25,samples.DefaultIfEmpty().Max()*1.2);
        for(int i=0;i<members.Length;i++){
            var m=members[i];
            if(!store.Probe)continue;
            double hue=i*2.399963+4.1;
            byte Channel(double offset)=>(byte)((light?105:157)+93*Math.Cos(hue+offset));
            Brush color=new SolidColorBrush(Color.FromRgb(Channel(0),Channel(-2.094),Channel(2.094)));
            history.TryGetValue(m.Id,out var values);
            var label=T(m.Name,12);label.MaxWidth=104;label.ToolTip=$"{m.Name} · {m.Address}";
            var val=values==null?"…":values[^1]<0?"无响应":values[^1]+" ms";
            var entry=Horizontal(new Ellipse{Width=9,Height=9,Fill=color,Margin=new Thickness(0,0,6,0)},label,T("   "+val,12,"Muted"));
            entry.Margin=new Thickness(0,8,18,0);legend.Children.Add(entry);
            if(values==null)continue;
            Polyline line=null;
            for(int j=0;j<values.Count;j++){
                if(values[j]<0){line=null;continue;}
                var pt=new Point((w-6)*(60-values.Count+j)/59+3,65-60*values[j]/max);
                if(line==null){
                    line=new Polyline{Stroke=color,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round};
                    chart.Children.Add(line);
                }
                line.Points.Add(pt);
                if(j==values.Count-1||values[j+1]<0){
                    var d=new Ellipse{Width=6,Height=6,Fill=color};
                    Canvas.SetTop(d,pt.Y-3);Canvas.SetLeft(d,pt.X-3);chart.Children.Add(d);
                }
            }
        }
        if(samples.Length==0){
            var empty=T(!Active?"网络尚未启动":!store.Probe?"监测已关闭":legend.Children.Count==0?"等待成员握手":history.Count==0?"正在检测":"已握手，Ping 无响应",13,"Muted");empty.Background=B("Card");empty.Padding=new Thickness(14,3,14,3);
            empty.Measure(new Size(w,h));Canvas.SetTop(empty,22);Canvas.SetLeft(empty,(w-empty.DesiredSize.Width)/2);chart.Children.Add(empty);
        }
    }
}
