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
    bool Editable()=>!busy&&!Active&&!Tunnel.Installed();
    Button EditButton(string text,Action click,bool primary=false,string icon=null){
        var b=Btn(text,click,primary,icon);b.IsEnabled=Editable();
        if(!b.IsEnabled)b.ToolTip="先停止网络，再更改配置";return b;
    }
    void Profiles(){
        Commands.Children.Add(EditButton("添加网络",()=>ProfileEditor(null),true,"\uE710"));
        foreach(var profile in store.Profiles){
            var name=T(profile.Name,16,"Ink",true);
            var actions=Horizontal();
            if(profile!=P)actions.Children.Add(EditButton("切换",()=>{
                store.Index=store.Profiles.IndexOf(profile);store.Save();Log("切换到 "+P.Name);ShowPage(0);
            }));
            else actions.Children.Add(Badge("当前网络"));
            var edit=IconButton("\uE70F","编辑网络",()=>ProfileEditor(profile));edit.IsEnabled=Editable();actions.Children.Add(edit);
            if(profile!=P){
                var delete=IconButton("\uE74D","删除网络",async ()=>{if(await Prompt("删除网络？","将从本机删除「"+profile.Name+"」的网络配置。","删除网络")==1){
                    var current=P;store.Profiles.Remove(profile);store.Index=store.Profiles.IndexOf(current);store.Save();ShowPage(1);}});
                delete.IsEnabled=Editable();actions.Children.Add(delete);
            }
            var details=new StackPanel();details.Children.Add(name);
            var desc=T((profile.Gateway?"网关":"客户端")+"     "+profile.Address+(profile.Legacy?"     PalWG 身份":""),13,"Muted");
            desc.Margin=new Thickness(0,6,0,0);details.Children.Add(desc);
            var c=Card(Columns(new double[]{1,0},details,actions));c.Margin=new Thickness(0,0,0,10);Body.Children.Add(c);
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
    void Submit(Window dlg,StackPanel form,Action save){
        var warn=T("",12,"Warn");warn.Margin=new Thickness(0,12,0,0);warn.TextWrapping=TextWrapping.Wrap;form.Children.Add(warn);
        var ok=Btn("保存",()=>{try{save();dlg.DialogResult=true;}catch(Exception ex){warn.Text=ex.Message;}},true);
        var cancel=Btn("取消",dlg.Close);cancel.IsCancel=true;
        ok.IsDefault=true;ok.Width=cancel.Width=94;cancel.Margin=new Thickness(0,0,9,0);
        var row=Horizontal(cancel,ok);row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,15,0,0);
        form.Children.Add(row);
        if(dlg.ShowDialog()==true){store.Save();ShowPage(page);}
    }
    void ProfileEditor(Profile old){
        var dlg=Dialog(old==null?"添加网络":"编辑网络",out var form);
        var name=Field(form,"网络名称",old?.Name??"",30);
        var role=new CheckBox{Content="作为网关创建网络",IsChecked=old?.Gateway??true,IsEnabled=old==null,Margin=new Thickness(0,18,0,4)};
        form.Children.Add(role);
        var client=new StackPanel();form.Children.Add(client);
        var pub=Field(client,"网关 WireGuard 公钥",old?.Gateway==false?old.Peers[0].Key:"");
        var id=Field(client,"本机虚拟地址末段（10.77.0.2 至 10.77.0.254）",old?.Id.ToString()??"2",3);
        var automatic=new CheckBox{Content="通过 HTTPS 同步网关地址并启用网络密码",IsChecked=old?.Sync??false,Margin=new Thickness(0,18,0,4)};
        form.Children.Add(automatic);
        var manual=new StackPanel();form.Children.Add(manual);
        var ep=Field(manual,"网关 IPv4:端口",old?.Endpoint??"");
        var sync=new StackPanel();form.Children.Add(sync);
        var host=Field(sync,"同步服务器域名",old?.Server??"",253);
        var caption=T(old?.Sync==true?"网络密码（留空保留原密码）":"网络密码",13,"Muted");
        caption.Margin=new Thickness(0,14,0,6);sync.Children.Add(caption);
        var password=new PasswordBox{Background=B("DialogFill"),Foreground=B("Ink"),BorderBrush=B("Line"),Padding=new Thickness(9,7,9,7)};
        sync.Children.Add(password);
        void ShowRole(){
            client.Visibility=role.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
            manual.Visibility=role.IsChecked==true||automatic.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
            sync.Visibility=automatic.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        }
        role.Click+=(_,_)=>ShowRole();automatic.Click+=(_,_)=>ShowRole();ShowRole();
        Submit(dlg,form,()=>{
            var net=new Profile{Name=name.Text.Trim(),Legacy=old?.Legacy??false};
            if(store.Profiles.Any(x=>x!=old&&x.Name==net.Name))throw new Exception("此网络名称已存在。");
            if(role.IsChecked!=true){
                if(!int.TryParse(id.Text,out int n)||n<2||n>254)throw new Exception("地址末段应为 2 至 254。");
                net.Id=n;net.Endpoint=automatic.IsChecked==true?"":ep.Text.Trim();net.Peers.Add(new Peer("网关",1,pub.Text.Trim()));
            }else if(old!=null)net.Peers=old.Peers;
            if(automatic.IsChecked==true)DirectorySync.Configure(net,old,host.Text,password.Password);
            net.Validate();
            if(old==null){store.Profiles.Add(net);store.Index=store.Profiles.Count-1;}
            else store.Profiles[store.Profiles.IndexOf(old)]=net;
            Log("保存网络："+net.Name);
        });
    }
    static readonly string[] policies={"完全互通","仅网关","仅指定成员","禁止接入"};
    bool Referenced(Peer peer)=>peer!=null&&P.Peers.Any(x=>x.Policy==Access.Selected&&x.TargetKey==peer.Key);
    void PeerEditor(Peer old){
        var dlg=Dialog(old==null?"添加成员":"编辑成员",out var form);
        var nickname=Field(form,"设备名称",old?.Name??"",24);
        int free=Enumerable.Range(2,253).FirstOrDefault(n=>P.Peers.All(m=>m.Id!=n));
        var id=Field(form,"虚拟地址末段（10.77.0.2 至 10.77.0.254）",(old?.Id??free).ToString(),3);
        var key=Field(form,"成员 WireGuard 公钥",old?.Key??"");
        var caption=T("访问权限",13,"Muted");caption.Margin=new Thickness(0,16,0,6);form.Children.Add(caption);
        var policy=new ComboBox{ItemsSource=policies,SelectedIndex=(int)(old?.Policy??Access.Full),Padding=new Thickness(9,7,9,7)};
        form.Children.Add(policy);
        var targets=P.Peers.Where(x=>x!=old&&x.Policy!=Access.Disabled).ToArray();
        var target=new ComboBox{ItemsSource=targets.Select(x=>$"{x.Name}   ·   10.77.0.{x.Id}").ToArray(),
            SelectedIndex=Array.FindIndex(targets,x=>x.Key==old?.TargetKey),Margin=new Thickness(0,8,0,0),Padding=new Thickness(9,7,9,7)};
        form.Children.Add(target);
        var hint=T("",12,"Muted");hint.Margin=new Thickness(0,8,0,0);hint.TextWrapping=TextWrapping.Wrap;form.Children.Add(hint);
        void Explain(){
            target.Visibility=policy.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            hint.Text=policy.SelectedIndex switch{
                0=>"允许访问网关和其他成员，仍受对方权限限制。",
                1=>"允许访问网关，不与其他成员互通。",
                2=>"仅与选中的成员互通，不限端口。网关仅保留 ICMP 诊断。",
                _=>"保留成员资料，不加载该成员的 WireGuard 公钥。"};
        }
        policy.SelectionChanged+=(_,_)=>Explain();Explain();
        Submit(dlg,form,()=>{
            if(!int.TryParse(id.Text,out var n)||n<2||n>254||P.Peers.Any(x=>x!=old&&x.Id==n))throw new Exception("请输入未使用的 2 至 254。");
            var k=key.Text.Trim();
            if(!Profile.ValidKey(k)||P.Peers.Any(x=>x!=old&&x.Key==k)||k==Tunnel.Public(P))throw new Exception("公钥无效、重复或属于本机。");
            if(string.IsNullOrWhiteSpace(nickname.Text))throw new Exception("请输入设备名称。");
            var access=(Access)policy.SelectedIndex;
            if(Referenced(old)&&(access==Access.Disabled||access==Access.GatewayOnly||old.Key!=k))
                throw new Exception("请先解除其他成员对此设备的访问授权。");
            Peer selected=null;
            if(access==Access.Selected){
                if(target.SelectedIndex<0)throw new Exception("请选择允许互通的成员。");
                selected=targets[target.SelectedIndex];
                if(selected.Policy==Access.GatewayOnly||selected.Policy==Access.Selected&&selected.TargetKey!=k||
                   P.Peers.Any(x=>x.Policy==Access.Selected&&x.TargetKey==k&&x!=selected))
                    throw new Exception("成员之间的权限冲突，请先调整对方权限。");
            }
            var item=new Peer(nickname.Text.Trim(),n,k,access,selected?.Key);
            if(old==null)P.Peers.Add(item);else P.Peers[P.Peers.IndexOf(old)]=item;
            Log("已保存成员："+item.Name);
        });
    }
    void Members(){
        if(P.Gateway)Commands.Children.Add(EditButton("添加成员",()=>PeerEditor(null),true,"\uE710"));
        else Commands.Children.Add(EditButton("编辑网关",()=>ProfileEditor(P),true,"\uE70F"));
        var pub=Btn("复制本机公钥",()=>Copy(Tunnel.Public(P)),false,"\uE8C8");
        Body.Children.Add(Card(Columns(new double[]{1,0},T(P.Name+"   /   "+P.Address,15,"Ink",true),pub)));
        Section("已配置的设备");
        rows=new StackPanel();Body.Children.Add(Card(rows,0));RefreshPeers();
        var note=T(P.Gateway?"成员之间须双方均允许才能互通。权限按设备生效，不限制端口。":"成员访问权限由网关管理。",13,"Muted");note.Margin=new Thickness(0,16,0,0);Body.Children.Add(note);
        if(!Editable())Body.Children.Add(T("停止网络后可编辑成员。",13,"Muted"));
    }
    bool Online(Peer p)=>Active&&handshakes.TryGetValue(p.Key,out var lastTime)&&lastTime>0&&DateTimeOffset.UtcNow.ToUnixTimeSeconds()-lastTime<180;
    void RefreshPeers(){
        if(page!=0&&page!=2)return;
        rows.Children.Clear();
        if(page==0)memberState.Text=$"{P.Peers.Count(Online)} / {P.Peers.Count(m=>m.Policy!=Access.Disabled)} 近期握手";
        void Row(Peer m){
            bool me=m==null;
            var actions=Horizontal();
            if(page==2&&!me){
                actions.Children.Add(IconButton("\uE8C8","复制公钥",()=>Copy(m.Key)));
                if(P.Gateway){
                    var edit=IconButton("\uE70F","编辑",()=>PeerEditor(m));
                    var del=IconButton("\uE74D","移除",async ()=>{if(Referenced(m)){Notify("请先解除其他成员对此设备的访问授权");return;}if(await Prompt("移除成员？","将「"+m.Name+"」从当前网络移除。","移除成员")==1){P.Peers.Remove(m);store.Save();RefreshPeers();}});
                    edit.IsEnabled=del.IsEnabled=Editable();actions.Children.Add(edit);actions.Children.Add(del);
                }
            }
            var icon=Glyph(me?"\uE7F4":"\uE77B","Ink",16);icon.Margin=new Thickness(0,0,10,0);
            var label=T(me?"本机":m.Name);label.MaxWidth=page==2?100:142;
            actions.Width=page==2?(P.Gateway?102:34):0;
            string state=me?(Active?"运行中":"未启动"):(!Active?"未连接":Online(m)?"已握手":"等待握手");
            if(m?.Policy==Access.Disabled)state="已禁用";
            var st=T(state,13,Active&&(me||Online(m))?"Good":"Muted");st.Margin=new Thickness(0,0,6,0);
            var role=T((me?P.Id:m.Id)==1?"网关":page==2&&!me?policies[(int)m.Policy]:"客户端",13,"Muted");
            if(m?.Policy==Access.Selected)role.ToolTip="仅允许："+P.Peers.FirstOrDefault(x=>x.Key==m.TargetKey)?.Name;
            var row=Columns(new double[]{1.35,1,0.7,0,0},Horizontal(icon,label),T(me?P.Address:"10.77.0."+m.Id,13,"Muted"),
                role,st,actions);
            rows.Children.Add(new Border{BorderBrush=B("Line"),BorderThickness=new Thickness(0,me?0:1,0,0),Padding=new Thickness(18,5,12,5),MinHeight=47,Child=row});
        }
        Row(null);foreach(var m in P.Peers.OrderBy(x=>x.Id))Row(m);
    }
    TextBlock diagnosticTarget;
    Peer Target()=>P.Peers.FirstOrDefault(Online)??P.Peers.FirstOrDefault(x=>x.Policy!=Access.Disabled);
    string TargetLabel()=>Target() is Peer t?"10.77.0."+t.Id:"未配置";
    void Diagnostics(){
        var btn=Btn(testing?"检测中…":"开始检测",()=>_=Check(),true,"\uE9D9");
        btn.IsEnabled=!testing&&!busy;Commands.Children.Add(btn);
        var panel=new StackPanel();
        void Entry(string k,string v){panel.Children.Add(Columns(new double[]{1,0},T(k),T(v,14,"Muted")));}
        Entry("当前网络",P.Name);panel.Children.Add(Line());
        Entry("WireGuard 组件",File.Exists(Path.Combine(Store.Tools,"wg.exe"))?"已找到":"未找到");panel.Children.Add(Line());
        Entry("隧道适配器",Tunnel.Adapter()==null?"未启动":"LinkNat01");panel.Children.Add(Line());
        diagnosticTarget=T(TargetLabel(),14,"Muted");
        panel.Children.Add(Columns(new double[]{1,0},T("当前检测目标"),diagnosticTarget));Body.Children.Add(Card(panel));
        Section("检测结果");checkResult=T(testing?"正在检测…":statusLog==""?"等待检测":statusLog,14,"Muted");checkResult.TextWrapping=TextWrapping.Wrap;
        Body.Children.Add(Card(checkResult));
    }
    async Task Check(){
        testing=true;DiagnosticsRefresh();
        var p=P;
        try{
            var list=new List<string>();
            var ports=IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
            if(p.Gateway)foreach(var port in new[]{51820,51821})list.Add($"UDP {port}   "+(ports.Any(x=>x.Port==port)?"已占用":"空闲"));
            if(!Active)list.Add("网络未启动，跳过成员连通性检测。");
            else if(Target() is Peer target){
                var values=new List<long>();
                for(int i=0;i<5&&Active&&!busy&&p==P;i++){long v=await PingOnce(target);if(v>=0)values.Add(v);await Task.Delay(300);}
                list.Add($"10.77.0.{target.Id}   响应   "+values.Count+"/5"+(values.Count>0?$"    平均 {values.Average():F0} ms":"    无响应，可能未允许 ICMP"));
            }
            statusLog=string.Join("\n\n",list);Log(string.Join("   ",list));
        }catch(Exception ex){statusLog=ex.Message;}
        finally{testing=false;DiagnosticsRefresh();}
    }
    void DiagnosticsRefresh(){if(page==3){ShowPage(3);if(!testing)checkResult.Text=statusLog;}}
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
        SettingRow("\uE771","强调色",palette);
        Section("窗口与托盘");
        SettingRow("\uE8BB","关闭窗口时",Choice(new[]{"询问","托盘","退出"},store.CloseMode,x=>store.CloseMode=x));
        SettingRow("\uE921","最小化到系统托盘",ToggleSwitch(store.Tray,x=>store.Tray=x));
        Section("网络监测");
        SettingRow("\uE9D9","每秒检测所有已握手成员的延迟",ToggleSwitch(store.Probe,x=>{store.Probe=x;history.Clear();}));
        Section("快捷键");
        SettingRow("\uE722","PrtSc 调用 Windows 截图",ToggleSwitch(store.PrintScreen,x=>store.PrintScreen=x));
    }
    void About(){
        var text=new StackPanel{Margin=new Thickness(16,0,0,0)};
        var version=typeof(Shell).Assembly.GetName().Version.ToString(3);
        text.Children.Add(T("LinkNat  "+version,16,"Ink",true));
        text.Children.Add(T("虚拟局域网工具",13,"Muted"));
        Body.Children.Add(Card(Columns(new double[]{1,0},Horizontal(Art("mark",36),text),
            Btn("复制版本信息",()=>Copy($"LinkNat {version} / Windows x64"),false,"\uE8C8"))));
        SettingRow("\uE774","网络协议",T("WireGuard   /   IPv4 UDP",13,"Muted"));
        SettingRow("\uE968","隧道 MTU",T("1280 B",13,"Muted"));
        SettingRow("\uE8B7","安装位置",T(Store.Root,13,"Muted"));
        SettingRow("\uE9F9","Fluent UI System Icons",Btn("查看许可",()=>System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(Path.Combine(Store.Root,"FluentIcons-LICENSE.txt")){UseShellExecute=true})));
    }
    async Task Toggle(){
        if(busy)return;
        if(!Active&&!Tunnel.Installed()&&P.Peers.Count==0){ShowPage(2);PeerEditor(null);return;}
        busy=true;ShowPage(page);
        try{
            var p=P;
            if(Active){StopSync();await Task.Run(tunnel.Stop);}
            else if(Tunnel.Installed())await Task.Run(tunnel.Recover);
            else {
                var directory=p.Sync?new DirectorySync(p):null;
                var endpoint=p.Sync&&!p.Gateway?await directory.Exchange(null,default):p.Endpoint;
                await Task.Run(()=>tunnel.Start(p,directory,endpoint));
                if(directory!=null){
                    lifetime=new();
                    _=Follow(p,directory,lifetime.Token);
                }
            }
            Log(Active?"隧道已启动："+p.Address:"网络已停止");
        }catch(Exception ex){Error(ex);}
        finally{busy=false;history.Clear();handshakes.Clear();last=default;tick=0;send=receive="—";ShowPage(page);}
    }
    System.Threading.CancellationTokenSource lifetime;
    string syncState="";
    TextBlock syncLabel;
    void StopSync(){
        lifetime?.Cancel();lifetime?.Dispose();lifetime=null;syncState="";
    }
    async Task Follow(Profile profile,DirectorySync directory,System.Threading.CancellationToken token){
        string previous="";
        DateTime next=DateTime.MinValue;
        void Status(string state){
            if(token.IsCancellationRequested||state==syncState)return;
            syncState=state;Log(state);
            if(page==0&&syncLabel!=null)syncLabel.Text=state;
        }
        try{
            while(!token.IsCancellationRequested&&Active){
                var current=tunnel.Endpoint;
                if(profile.Gateway&&current=="")Status("等待公网映射");
                else if(DateTime.UtcNow>=next||current!=previous){
                    previous=current;
                    try{
                        var address=await directory.Exchange(current,token);
                        token.ThrowIfCancellationRequested();
                        if(!profile.Gateway&&address!=current){
                            await Task.Run(()=>tunnel.UpdateEndpoint(profile,address,token),token);
                            previous=address;
                        }
                        Status(profile.Gateway?"已发布加密地址":"已同步网关地址");
                        next=DateTime.UtcNow.AddSeconds(profile.Gateway?25:15);
                    }catch(Exception ex)when(!token.IsCancellationRequested){
                        Status("同步失败，正在重试");Log(ex.Message);
                        next=DateTime.UtcNow.AddSeconds(15);
                    }
                }
                await Task.Delay(1000,token);
            }
        }catch(Exception)when(token.IsCancellationRequested){}
    }
    static async Task<long> PingOnce(Peer target){
        try{
            using var ping=new Ping();
            var reply=await ping.SendPingAsync("10.77.0."+target.Id,900);
            return reply.Status==IPStatus.Success?reply.RoundtripTime:-1;
        }catch{return -1;}
    }
    string send="—",receive="—";
    static string Speed(double n)=>n>=1048576?$"{n/1048576:F1} MB/s":$"{Math.Max(0,n)/1024:F1} KB/s";
    void UpdateReadings(){
        if(page!=0)return;
        address.Text=Endpoint!=""?Endpoint:Active?"等待映射":"未映射";
        copyEndpoint.Visibility=Endpoint==""?Visibility.Collapsed:Visibility.Visible;
        down.Text=Active?receive:"—";up.Text=Active?send:"—";
        var latest=history.Values.Select(s=>s[^1]).Where(v=>v>=0).ToArray();
        delay.Text=latest.Length>0?$"{latest.Average():F0} ms":history.Count==0?"—":"超时";
        chartNote.Text=!store.Probe?"延迟监测已关闭":"延迟趋势";
        Draw();
    }
    async Task Sample(){
        if(sampling||busy||!Active)return;
        sampling=true;var p=P;
        try{
            var adapter=Tunnel.Adapter();
            if(tunnel.RelayDead||adapter==null){Log("隧道异常停止");await Toggle();Notify("连接中断，请检查日志");return;}
            var stats=adapter.GetIPStatistics();
            var now=DateTime.UtcNow;
            if(last!=default){
                send=Speed((stats.BytesSent-tx)/(now-last).TotalSeconds);
                receive=Speed((stats.BytesReceived-rx)/(now-last).TotalSeconds);
            }
            last=now;rx=stats.BytesReceived;tx=stats.BytesSent;
            if(tick++%5==0){
                var hs=await Task.Run(Tunnel.Handshakes);
                if(!Active||busy||p!=P)return;
                handshakes.Clear();foreach(var pair in hs)handshakes.Add(pair.Key,pair.Value);RefreshPeers();
            }
            if(page==3&&diagnosticTarget!=null)diagnosticTarget.Text=TargetLabel();
            if(store.Probe){
                var online=p.Peers.Where(Online).ToArray();
                var results=await Task.WhenAll(online.Select(PingOnce));
                if(!Active||busy||p!=P||!store.Probe)return;
                foreach(var id in history.Keys.Except(online.Select(m=>m.Id)).ToArray())history.Remove(id);
                for(int i=0;i<online.Length;i++){
                    var id=online[i].Id;
                    if(!history.TryGetValue(id,out var series))history[id]=series=new();
                    series.Add(results[i]);if(series.Count>60)series.RemoveAt(0);
                }
            }
            UpdateReadings();
        }catch(Exception ex){if(Active)Log(ex.Message);}
        finally{sampling=false;}
    }
#if DEBUG
    async void PreviewCheck(object sender,EventArgs e){
        ContentRendered-=PreviewCheck;
        void Capture(FrameworkElement el,string name){
            var bmp=new RenderTargetBitmap((int)el.ActualWidth,(int)el.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(el);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var output=File.Create(Path.Combine(Store.Data,name+".png"));encoder.Save(output);
        }
        store.Collapsed=false;
        for(int i=0;i<8;i++){
            store.ThemeMode=i is 5 or 7?"深色":"浅色";
            if(i==7){store.Collapsed=true;Width=760;Height=540;}
            Theme();Frame.Background=B("Surface");
            ShowPage(i%7);await Task.Delay(250);Capture(Frame,"view"+i);
        }
        foreach(var design in new[]{"深色","浅色"}){
            store.ThemeMode=design;Theme();
            var traySample=new Border{Background=B("Surface"),CornerRadius=new CornerRadius(8),Width=207,Child=MenuContent(()=>{}),Resources=Resources,DataContext=this};
            traySample.Measure(new Size(207,double.PositiveInfinity));traySample.Arrange(new Rect(traySample.DesiredSize));traySample.UpdateLayout();
            Capture(traySample,light?"tray-light":"tray");
        }
        var report=new List<string>{"Mica="+(B("Glass")==Clear)};
        try{
            AccessRules.Apply(new[]{new Peer("A",2,"a"),new Peer("B",3,"b",Access.Selected,"a"),
                new Peer("C",4,"c",Access.GatewayOnly)},true);
            report.Add("WFP rollback OK");
        }catch(Exception ex){report.Add(ex.Message);}
        timer.Stop();
        store.Collapsed=false;Width=960;Height=720;Frame.Background=B("Surface");
        var saved=P.Peers;
        P.Peers=Enumerable.Range(2,3).Select(i=>new Peer("成员 "+i,i,i.ToString())).ToList();
        foreach(var peer in P.Peers){
            handshakes[peer.Key]=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            history[peer.Id]=Enumerable.Range(0,60).Select(i=>(long)(peer.Id*12+5*Math.Sin(i*.45+peer.Id))).ToList();
        }
        tunnel.Running=true;
        ShowPage(0);await Task.Delay(300);Capture(Frame,"multi");
        report.Add("Curves="+legend.Children.Count);
        tunnel.Running=false;P.Peers=saved;history.Clear();handshakes.Clear();
        ShowPage(5);await Task.Delay(300);Capture(Frame,"settings");
        void Pick(int index)=>((Button)PromptActions.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        store.Collapsed=false;Width=960;Height=640;
        foreach(var design in new[]{"深色","浅色"}){
            store.ThemeMode=design;Theme();Frame.Background=B("Surface");ShowPage(0);
            var test=Prompt("移除成员？","从当前网络移除此设备。","移除成员");await Task.Delay(250);
            Capture(Frame,light?"confirm":"confirm-dark");
            report.Add("FocusCancel="+((Button)PromptActions.Children[1]).IsFocused);
            Pick(1);
            report.Add("Cancel="+(await test==0&&Workspace.IsEnabled));
        }
        var accept=Prompt("移除成员？","从当前网络移除此设备。","移除成员");Pick(0);
        report.Add("Accept="+(await accept==1));
        store.CloseMode="询问";
        var picker=new ComboBox{ItemsSource=policies,SelectedIndex=2,Width=420};
        Body.Children.Clear();Body.Children.Add(picker);
        await Task.Delay(150);picker.IsDropDownOpen=true;await Task.Delay(300);
        var popup=(System.Windows.Controls.Primitives.Popup)picker.Template.FindName("PART_Popup",picker);
        Capture((FrameworkElement)popup.Child,"permissions");
        picker.IsDropDownOpen=false;ShowPage(2);
        RememberChoice.IsChecked=true;
        preview=false;
        Close();await Task.Delay(250);
        report.Add("Unchecked="+(RememberChoice.IsChecked==false));
        Capture(Frame,"close");
        Pick(0);await Task.Delay(250);
        report.Add("Hide="+!IsVisible+" Saved="+Store.Load().CloseMode);
        Restore();await Task.Delay(200);
        report.Add("Restore="+IsVisible);
        preview=true;
        File.WriteAllLines(Path.Combine(Store.Data,"test.txt"),report);
        Close();
    }
#endif
}
