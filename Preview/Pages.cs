using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace LinkNat;
public partial class Shell {
    bool Editable()=>!Active&&!busy;
    void Profiles(){
        var create=Btn("创建网络",()=>Editor(true),false,"\uE710");
        var join=Btn("加入网络",()=>Editor(false),true,"\uE774");
        create.IsEnabled=join.IsEnabled=Editable();
        create.Margin=new Thickness(0,0,8,0);
        if(!Configured){
            var box=new StackPanel{Margin=new Thickness(10,24,10,24)};
            box.Children.Add(Art("globe",54));
            var title=T("尚未加入网络",18,"Ink",true);
            title.HorizontalAlignment=HorizontalAlignment.Center;title.Margin=new Thickness(0,14,0,22);
            box.Children.Add(title);
            var choices=Horizontal(create,join);choices.HorizontalAlignment=HorizontalAlignment.Center;
            box.Children.Add(choices);Body.Children.Add(Card(box));return;
        }
        Commands.Children.Add(create);Commands.Children.Add(join);
        foreach(var profile in store.Profiles){
            var actions=Horizontal();
            if(profile==P)actions.Children.Add(Badge("当前网络"));
            else actions.Children.Add(Btn("切换",()=>{
                store.Index=store.Profiles.IndexOf(profile);store.Save();ShowPage(0);
            }));
            actions.Children.Add(IconButton("\uE70F","编辑网络",()=>Editor(profile.Gateway,profile)));
            actions.Children.Add(IconButton("\uE74D","删除网络",async ()=>{
                if(await Prompt("删除网络？","从本机移除「"+profile.Name+"」和保存的凭据。","删除")!=1||!Editable())return;
                var current=P;
                store.Profiles.Remove(profile);store.Index=Math.Max(0,store.Profiles.IndexOf(current));
                store.Save();ShowPage(1);
            }));
            actions.IsEnabled=Editable();
            var info=new StackPanel();
            info.Children.Add(T(profile.Name,16,"Ink",true));
            info.Children.Add(T(profile.Protocol+"   ·   "+(profile.Hosted?profile.Server:profile.Gateway?"监听 "+profile.Port:profile.Endpoint),13,"Muted"));
            var item=Card(Columns(new double[]{1,0},info,actions));item.Margin=new Thickness(0,0,0,8);Body.Children.Add(item);
        }
        if(!Editable())Body.Children.Add(T("停止网络后可切换或编辑配置。",13,"Muted"));
    }
    Window Dialog(string name,out StackPanel form){
        form=new StackPanel{Margin=new Thickness(24)};
        var dialog=new Window{Owner=this,Title="LinkNat · "+name,Width=485,SizeToContent=SizeToContent.Height,
            MaxHeight=SystemParameters.WorkArea.Height-16,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=B("Surface"),Foreground=B("Ink"),FontFamily=FontFamily,FontSize=14,Resources=Resources,
            Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        dialog.SourceInitialized+=(_,_)=>{var h=new System.Windows.Interop.WindowInteropHelper(dialog).Handle;Set(h,20,light?0:1);Set(h,33,2);};
        form.Children.Add(T(name,20,"Ink",true));return dialog;
    }
    TextBox Field(StackPanel panel,string title,string initial,int limit=64){
        var t=T(title,13,"Muted");t.Margin=new Thickness(0,14,0,6);panel.Children.Add(t);
        var f=new TextBox{Text=initial,MaxLength=limit};panel.Children.Add(f);return f;
    }
    void Editor(bool host,Profile old=null){
        var dlg=Dialog(old!=null?"编辑网络":host?"创建网络":"加入网络",out var form);
        var name=Field(form,"网络备注（仅本机）",old?.Name??(host?"我的网络":"好友网络"),30);
        var device=Field(form,"设备名称",old?.Device??Environment.MachineName,32);
        void Caption(string value){var t=T(value,13,"Muted");t.Margin=new Thickness(0,14,0,6);form.Children.Add(t);}
        var mode=new ComboBox{ItemsSource=new[]{"邀请码加入","手动连接"},SelectedIndex=old==null||old.Hosted?0:1,IsEnabled=old==null};
        if(!host){Caption("加入方式");form.Children.Add(mode);}
        bool Hosted()=>!host&&mode.SelectedIndex==0;
        var serverPanel=new StackPanel();form.Children.Add(serverPanel);
        var server=Field(serverPanel,"同步服务器域名",old?.Server??"",253);
        Caption("传输协议");
        var protocol=new ComboBox{ItemsSource=new[]{"UDP+TCP","TCP","UDP"},SelectedItem=old?.Protocol??"UDP+TCP"};
        form.Children.Add(protocol);
        var manual=new StackPanel();form.Children.Add(manual);
        var addr=Field(manual,host?"本地监听端口":"节点地址（双协议时填 TCP 地址）",host?(old?.Port??31880).ToString():old?.Endpoint??"",260);
        var extra=new StackPanel();manual.Children.Add(extra);
        var udp=Field(extra,"UDP 地址（留空使用相同地址和端口）",old?.UdpEndpoint??"",260);
        var label=T("",13,"Muted");label.Margin=new Thickness(0,14,0,6);form.Children.Add(label);
        var password=new PasswordBox{Background=B("DialogFill"),Foreground=B("Ink"),BorderBrush=B("Line"),Padding=new Thickness(9,7,9,7)};
        form.Children.Add(password);
        void Layout(){
            serverPanel.Visibility=Hosted()?Visibility.Visible:Visibility.Collapsed;
            manual.Visibility=Hosted()?Visibility.Collapsed:Visibility.Visible;
            extra.Visibility=!host&&protocol.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
            label.Text=(Hosted()?"邀请码":"网络密码")+(old==null?"":"（留空不变）");
        }
        mode.SelectionChanged+=(_,_)=>{password.Clear();Layout();};
        protocol.SelectionChanged+=(_,_)=>Layout();Layout();
        void save(){
            var item=new Profile{Name=name.Text.Trim(),Device=device.Text.Trim(),Gateway=host,
                Protocol=(string)protocol.SelectedItem,Credential=old?.Credential};
            if(host){
                if(!int.TryParse(addr.Text,out int port))throw new Exception("请输入有效端口。");
                item.Port=port;
            }else if(Hosted()){
                item.Server=server.Text.Trim().ToLowerInvariant();
                if(item.Server=="")throw new Exception("请填写服务器域名。");
                if(old?.Server==item.Server)item.Node=old.Node;
                else if(password.Password.Length==0)throw new Exception("请填写邀请码。");
            }else{
                item.Endpoint=addr.Text.Trim();
                if(item.Dual)item.UdpEndpoint=udp.Text.Trim();
            }
            item.Validate();
            if(store.Profiles.Any(p=>p!=old&&p.Name==item.Name))throw new Exception("本机已有同名网络，请修改备注。");
            if(old==null||password.Password.Length>0)item.SetPassword(password.Password);
            if(old==null){store.Profiles.Add(item);store.Index=store.Profiles.Count-1;}
            else store.Profiles[store.Profiles.IndexOf(old)]=item;
        }
        var warn=T("",12,"Warn");warn.Margin=new Thickness(0,12,0,0);warn.TextWrapping=TextWrapping.Wrap;form.Children.Add(warn);
        var ok=Btn(old!=null?"保存":host?"创建并启动":"加入网络",()=>{try{save();dlg.DialogResult=true;}catch(Exception ex){warn.Text=ex.Message;}},true);
        var cancel=Btn("取消",dlg.Close);cancel.IsCancel=true;
        ok.IsDefault=true;ok.Width=cancel.Width=94;cancel.Margin=new Thickness(0,0,9,0);
        var row=Horizontal(cancel,ok);row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,15,0,0);
        form.Children.Add(row);
        if(dlg.ShowDialog()==true){store.Save();ShowPage(old==null?0:page);if(old==null)_=Toggle();}
    }
    void Logs(){
        Commands.Children.Add(Btn("复制日志",()=>Copy(string.Join(Environment.NewLine,logs)),false,"\uE8C8"));
        var panel=new StackPanel();
        foreach(var text in logs){var item=T(text,13);item.TextWrapping=TextWrapping.Wrap;item.Margin=new Thickness(0,6,0,6);panel.Children.Add(item);}
        Body.Children.Add(Card(panel));
    }
    void Settings(){
        SettingRow("\uE790","应用主题",Choice(new[]{"浅色","深色","系统"},store.ThemeMode,x=>store.ThemeMode=x));
        var palette=Horizontal();
        void Choose(string hex){store.Accent=hex;store.Save();Theme();ShowPage(5);}
        foreach(var hex in new[]{"#0067C0","#007B69","#7251B5","#AF306F","#B54513","#43566B",store.Accent}.Distinct()){
            var swatch=IconButton("",hex,()=>Choose(hex));swatch.Width=32;
            var dot=new Grid{Width=23,Height=23};
            dot.Children.Add(new System.Windows.Shapes.Ellipse{Fill=Hex(hex),Stroke=B("Line")});
            if(hex==store.Accent){var check=Glyph("\uE73E","OnAccent",13);check.HorizontalAlignment=HorizontalAlignment.Center;dot.Children.Add(check);}
            swatch.Content=dot;palette.Children.Add(swatch);
        }
        palette.Children.Add(IconButton("\uE790","自定义颜色",()=>{
            using var picker=new System.Windows.Forms.ColorDialog{FullOpen=true,Color=System.Drawing.ColorTranslator.FromHtml(store.Accent)};
            if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)Choose($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
        }));
        if(!App.Lite)SettingRow("\uE771","强调色",palette);
        Section("窗口与托盘");
        SettingRow("\uE8BB","关闭窗口时",Choice(new[]{"询问","托盘","退出"},store.CloseMode,x=>store.CloseMode=x));
        SettingRow("\uE921","最小化到系统托盘",ToggleSwitch(store.MinimizeToTray,x=>store.MinimizeToTray=x));
        Section("网络监测");
        SettingRow("\uE9D9","显示成员延迟",ToggleSwitch(store.Probe,x=>{store.Probe=x;history.Clear();}));
        Section("快捷键");
        SettingRow("\uE722","PrtSc 调用 Windows 截图",ToggleSwitch(store.PrintScreen,x=>store.PrintScreen=x));
        if(App.Lite)SettingRow("\uE946","关于",Btn("版本与更新",()=>ShowPage(6)));
    }
    void About(){
        Body.Children.Add(Card(Horizontal(Art("mark",36),T("    "+App.Brand+"   1.1.0",16,"Ink",true))));
        SettingRow("\uE774","网络核心",T("EasyTier 2.7.2  ·  IPv4",13,"Muted"));
        SettingRow("\uE895","应用更新",Btn("检查更新",()=>_=Updates()));
        foreach(var file in new[]{"EasyTier-LICENSE","NatMap-LICENSE","FluentIcons-LICENSE","Wintun-LICENSE","WinPcap-LICENSE","ThirdParty"})
            SettingRow("\uE8A5",file.Split('-')[0],Btn("查看说明",()=>Open(Path.Combine(Store.Tools,file+".txt"))));
    }
    void Open(string url)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});
    async Task Updates(){
        try{
            using var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(10)};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LinkNat/1.1.0");
            using var doc=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/HLity/LinkNat/releases/latest"));
            string tag=doc.RootElement.GetProperty("tag_name").GetString();
            string notes=doc.RootElement.GetProperty("body").GetString()??"";
            if(await Prompt("GitHub 最新正式版 "+tag,"当前：1.1.0\n\n"+notes,"打开下载页","关闭")==1)
                Open("https://github.com/HLity/LinkNat/releases/latest");
        }catch{Notify("检查更新失败，请稍后重试");}
    }
    TextBlock stateText,ipText;
    void Members(){
        if(!Configured){Profiles();return;}
        rows=new StackPanel();Body.Children.Add(Card(rows));RefreshPeers();
    }
    void RefreshPeers(){
        rows.Children.Clear();
        void Row(string name,string ip,string path,string delay){
            var copy=IconButton("\uE8C8","复制虚拟地址",()=>Copy(ip));copy.IsEnabled=ip!="—";
            var line=Columns(new double[]{1.1,1,1,.7,0},T(name,14,"Ink",true),T(ip,13),T(path,13,"Muted"),T(delay,13,"Muted"),copy);
            line.Margin=new Thickness(14,5,8,5);rows.Children.Add(line);
        }
        Row(P.Device,P.Address,"本机",Active?"运行中":"未启动");
        foreach(var peer in P.Peers.OrderBy(x=>x.Id))Row(peer.Name,peer.Address,peer.Route,store.Probe&&peer.Delay>=0?peer.Delay+" ms":"—");
        if(page==0)memberState.Text=P.Peers.Count+" 位远端成员";
    }
    void Diagnostics(){
        SettingRow("\uE968","虚拟网卡",T(Tunnel.Adapter()?.Name??"未启动"));
        SettingRow("\uE774","节点地址",T(Endpoint==""?"—":Endpoint));
        Section("成员连通性");
        foreach(var m in P.Peers){
            var result=T("等待检测",13,"Muted");
            var test=Btn("检测",async ()=>{
                try{using var ping=new Ping();var r=await ping.SendPingAsync(m.Address,1500);
                    result.Text=r.Status==IPStatus.Success?r.RoundtripTime+" ms   ":"无响应   ";}
                catch{result.Text="检测失败   ";}
            });
            SettingRow("\uE9D9",m.Address,Horizontal(result,test));
        }
        if(P.Peers.Count==0)Body.Children.Add(Card(T("暂无在线成员",13,"Muted")));
    }
    int generation;
    async Task Toggle(){
        if(busy||!Configured)return;
        busy=true;generation++;history.Clear();last=default;send=receive="—";
        P.Peers.Clear();P.Id=0;ShowPage(page);
        try{
            if(Active){tunnel.Stop();Log("网络已停止");}
            else{await tunnel.Start(P);Log(P.Name+" · "+P.Protocol+" 网络已启动");}
        }catch(Exception ex){Error(ex);}
        finally{busy=false;ShowPage(page);}
    }
    string send="—",receive="—";
    static string Speed(double n)=>n>=1048576?$"{n/1048576:F1} MB/s":$"{Math.Max(0,n)/1024:F1} KB/s";
    void UpdateReadings(){
        if(page==2&&Configured){RefreshPeers();return;}
        if(page!=0||!Configured)return;
        stateText.Text=P.Protocol+"  ·  "+(busy?"处理中":!Active?"未启动":P.Peers.Count>0?"已连接":P.Gateway?"等待成员":"正在连接");
        stateText.Foreground=B(Active&&P.Peers.Count>0?"Good":"Muted");
        ipText.Text=P.Address;
        address.MaxWidth=App.Lite?250:330;
        var first=P.Dual?TcpAddress:Endpoint;
        address.Text=first!=""?first:Active?"未获取映射 · 本地端口 "+P.Port:"—";
        address.ToolTip=address.Text;copyEndpoint.IsEnabled=first!="";
        if(P.Dual){
            udpAddress.MaxWidth=address.MaxWidth;
            udpAddress.Text=UdpAddress!=""?UdpAddress:Active?"未获取映射":"—";
            udpAddress.ToolTip=udpAddress.Text;copyUdp.IsEnabled=UdpAddress!="";
        }
        if(P.Hosted)syncLabel.Text=Active?tunnel.SyncState:P.Server;
        up.Text=send;down.Text=receive;
        var values=P.Peers.Where(x=>x.Delay>=0).Select(x=>x.Delay).ToArray();
        delay.Text=store.Probe&&values.Length>0?$"{values.Average():F0} ms":"—";
        chartNote.Text="成员延迟";RefreshPeers();if(!App.Lite)Draw();
    }
    async Task Sample(){
        if(sampling||busy||!Active)return;
        if(tunnel.Failed){Log("网络核心已退出");await Toggle();Notify("网络核心已退出，请重新启动网络");return;}
        sampling=true;var current=generation;
        try{
            var (id,peers)=await tunnel.Read();
            if(current!=generation)return;
            if(P.Peers.Count!=peers.Count)Log("远端成员数："+peers.Count);
            P.Id=id;P.Peers=peers;
            foreach(var key in history.Keys.Where(k=>!peers.Any(m=>m.Id==k)).ToArray())history.Remove(key);
            if(store.Probe&&!App.Lite)foreach(var peer in peers){
                if(!history.TryGetValue(peer.Id,out var series))history[peer.Id]=series=new();
                series.Add(peer.Delay);if(series.Count>60)series.RemoveAt(0);
            }
            var stats=Tunnel.Adapter()?.GetIPStatistics();
            if(stats!=null){
                var now=DateTime.UtcNow;
                if(last!=default){
                    send=Speed((stats.BytesSent-tx)/(now-last).TotalSeconds);
                    receive=Speed((stats.BytesReceived-rx)/(now-last).TotalSeconds);
                }
                last=now;rx=stats.BytesReceived;tx=stats.BytesSent;
            }
            UpdateReadings();
        }catch(Exception ex){if(current==generation){Log(ex.Message);Notify("未能读取网络状态");}}
        finally{sampling=false;}
    }
}
