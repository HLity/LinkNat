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
    [STAThread]
    public static void Main(string[] args) {
        var mutexName=@"Local\LinkNat_Test_01";
#if DEBUG
        if(args.Contains("--preview-check"))mutexName+="_Preview";
#endif
        using var mutex=new System.Threading.Mutex(true,mutexName,out var first);
        if(!first){MessageBox.Show("LinkNat 已在运行，请从托盘打开。");return;}
        try {
            var app=new App();
            app.DispatcherUnhandledException+=(_,e)=>{MessageBox.Show(e.Exception.Message,"LinkNat");e.Handled=true;};
            app.Run(new Shell(args));
        } catch(Exception ex) {MessageBox.Show(ex.GetBaseException().Message,"LinkNat");}
    }
}

public partial class Shell : Window {
    readonly Store store=Store.Load();
    Profile P=>store.Current();
    readonly Tunnel tunnel=new();
    readonly Forms.NotifyIcon tray=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    readonly List<string> logs=new();
    readonly Dictionary<string,long> handshakes=new();
    readonly Dictionary<int,List<long>> history=new();
    WrapPanel legend;
    readonly string[] titles={"网络概览","我的网络","成员管理","网络诊断","运行日志","设置","关于"};
    readonly string[] icons={"home","globe","people","wrench_screwdriver","clipboard_text_edit","settings","mark"};
    int page,tick;
    bool busy,testing,sampling;
    long rx,tx;
    DateTime last;
    string statusLog="";
    TextBlock address,down,up,delay,chartNote,checkResult,memberState;
    Canvas chart;
    StackPanel rows;
    Button copyEndpoint;
    bool Active=>tunnel.Running;
    string Endpoint=>Active?tunnel.Endpoint:P.Endpoint;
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
        InitializeComponent();
        preview=false;
#if DEBUG
        preview=args.Contains("--preview-check");
#endif
        Theme();
        if(!preview)RestoreGeometry();
        SourceInitialized+=(_,_)=>ApplyGlass();
        SizeChanged+=(_,_)=>{if(Compact!=Rail.Width.Value.Equals(58d))RebuildNavigation();};
        var mini=IconButton("\uE921","最小化",()=>WindowState=WindowState.Minimized);
        var max=IconButton("\uE922","最大化或还原",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        var close=IconButton("\uE8BB","关闭",Close);
        foreach(var b in new[]{mini,max,close}){b.Width=47;b.Height=39;b.FontSize=12;Caption.Children.Add(b);}
        StateChanged+=(_,_)=>{
            Frame.Margin=new Thickness(WindowState==WindowState.Maximized?7:0);
            max.Content=WindowState==WindowState.Maximized?"\uE923":"\uE922";
            if(WindowState==WindowState.Minimized&&store.Tray)Hide();
        };
        InitTray();
        EventManager.RegisterClassHandler(typeof(Window),System.Windows.Input.Keyboard.PreviewKeyUpEvent,new System.Windows.Input.KeyEventHandler(CaptureKey),true);
        Closing+=OnClose;
        toastTimer.Tick+=(_,_)=>{Toast.Visibility=Visibility.Collapsed;toastTimer.Stop();};
        timer.Tick+=async (_,_)=>await Sample();
        Log("已载入网络："+P.Name);
        if(P.Legacy)Log("本机身份来自 PalWG，旧配置保持不变。");
        if(Tunnel.Installed())Log("检测到上次遗留的 LinkNat01 隧道。");
        ShowPage(0);
        timer.Start();
        SystemEvents.UserPreferenceChanged+=PreferencesChanged;
#if DEBUG
        if(preview)ContentRendered+=PreviewCheck;
#endif
    }
    void Log(string text){logs.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"   "+text);if(logs.Count>200)logs.RemoveAt(200);}
    void Notify(string text){ToastText.Text=text;Toast.Visibility=Visibility.Visible;toastTimer.Stop();toastTimer.Start();}
    void Copy(string v){if(string.IsNullOrWhiteSpace(v))return;Clipboard.SetText(v);Notify("已复制到剪贴板");}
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
            case 4: Logs();break;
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
        Rail.Width=new GridLength(Compact?58:222);
        var fold=IconButton("\uE700",Compact?"展开导航":"收起导航",()=>{
            if(ActualWidth<840)Width=Math.Min(960,SystemParameters.WorkArea.Width-10);
            store.Collapsed=!Compact;store.Save();RebuildNavigation();
        });
        fold.HorizontalAlignment=HorizontalAlignment.Left;fold.Width=44;fold.Margin=new Thickness(0,0,0,6);NavItems.Children.Add(fold);
        for(int j=0;j<titles.Length;j++){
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
        bool orphan=!Active&&Tunnel.Installed();
        var run=Btn(busy?"处理中…":orphan?"清理旧隧道":Active?"停止网络":"启动网络",()=>_=Toggle(),!Active,Active?"\uE71A":"\uE768");
        run.IsEnabled=!busy;
        var p=new StackPanel();
        var logo=Art("globe",36);
        var title=T(P.Name,16,"Ink",true);title.MaxWidth=182;title.Margin=new Thickness(0,0,10,0);title.ToolTip=P.Name;
        var info=new StackPanel{Margin=new Thickness(14,0,0,0)};
        info.Children.Add(title);
        var sub=T((P.Gateway?"网关":"客户端")+"   ·   "+(busy?"处理中":orphan?"待清理":Active?"运行中":"未启动"),12,Active?"Good":"Muted");sub.Margin=new Thickness(0,3,0,0);info.Children.Add(sub);
        var change=Btn("切换网络",()=>ShowPage(1));change.Margin=new Thickness(0,0,8,0);
        Body.Children.Add(Card(Columns(new double[]{1,0,0},Horizontal(logo,info),change,run)));
        var ip=T(P.Address);var own=Horizontal(ip,IconButton("\uE8C8","复制虚拟地址",()=>Copy(P.Address)));
        address=T("");copyEndpoint=IconButton("\uE8C8","复制网关地址",()=>Copy(Endpoint));
        var right=Horizontal(address,copyEndpoint);
        SettingRow("\uE968","虚拟地址",own);
        SettingRow("\uE774",P.Gateway?"公网映射":"网关地址",right);
        if(P.Sync){
            syncLabel=T(syncState==""?"未同步":syncState,13,"Link");
            syncLabel.ToolTip=P.Server;
            SettingRow("\uE72E","地址同步",syncLabel);
        }
        Section("网络活动");
        var activity=new StackPanel();
        up=T("",17);down=T("",17);delay=T("",17);
        activity.Children.Add(Columns(new double[]{1,1,1},Metric("\uE74A","上传速率",up),Metric("\uE74B","下载速率",down),Metric("\uE9D9","平均往返延迟",delay)));
        chart=new Canvas{Height=77,ClipToBounds=true,Margin=new Thickness(0,10,0,0)};
        chart.SizeChanged+=(_,_)=>Draw();activity.Children.Add(chart);
        chartNote=T("",12,"Muted");
        activity.Children.Add(Columns(new double[]{1,0},chartNote,T("最近 60 秒",12,"Muted")));
        legend=new WrapPanel();activity.Children.Add(legend);
        if(!Active){chart.Visibility=Visibility.Collapsed;activity.Children[2].Visibility=Visibility.Collapsed;}
        Body.Children.Add(Card(activity,15));
        memberState=T("",12,"Muted");
        var header=Columns(new double[]{1,0,0},T("网络成员",14,"Ink",true),memberState,IconButton("\uE72A","管理成员",()=>ShowPage(2)));
        header.Margin=new Thickness(0,13,0,5);Body.Children.Add(header);
        rows=new StackPanel();Body.Children.Add(Card(rows,0));
        UpdateReadings();RefreshPeers();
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
            if(!store.Probe||!Online(m))continue;
            double hue=i*2.399963+4.1;
            byte Channel(double offset)=>(byte)((light?105:157)+93*Math.Cos(hue+offset));
            Brush color=new SolidColorBrush(Color.FromRgb(Channel(0),Channel(-2.094),Channel(2.094)));
            history.TryGetValue(m.Id,out var values);
            var label=T(m.Name,12);label.MaxWidth=104;label.ToolTip=$"{m.Name} · 10.77.0.{m.Id}";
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
