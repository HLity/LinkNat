using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LinkNat;

sealed class Tunnel {
    public const string Device="LinkNatPreview";
    Process core,tcpMap;
    UdpBridge udpMap;
    string portal;
    volatile string tcp="";
    public string Tcp=>tcpMap is {HasExited:false}?tcp:"";
    public string Udp=>udpMap?.Endpoint??"";
    public string Endpoint=>Tcp==""?Udp:Udp==""?Tcp:"TCP "+Tcp+"\nUDP "+Udp;
    public string SyncState {get;private set;}="";
    public string RoomId {get;private set;}="";
    CancellationTokenSource lifetime;
    CancellationTokenSource speedLife;
    volatile string[] speedPeers=Array.Empty<string>();
    int speedId;
    public string SpeedError {get;private set;}="";
    public void UpdateSpeed(int id,List<Peer> peers){
        speedPeers=peers.Select(p=>p.Address).ToArray();
        if(speedId==id)return;
        StopSpeed();
        if(id is <1 or >254)return;
        speedId=id;
        speedLife=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _=ListenSpeed(IPAddress.Parse("10.78.0."+id),speedLife.Token);
    }
    async Task ListenSpeed(IPAddress address,CancellationToken ct){
        while(!ct.IsCancellationRequested){
            try{
                var server=Bandwidth.Serve(address,ip=>speedPeers.Contains(ip.ToString()),ct);
                if(!server.IsCompleted)SpeedError="";
                await server;
            }catch(Exception e){
                if(ct.IsCancellationRequested)return;
                SpeedError="本机测速监听失败："+e.Message;
                await Task.Delay(3000);
            }
        }
    }
    void StopSpeed(){
        speedLife?.Cancel();speedLife?.Dispose();speedLife=null;speedId=0;SpeedError="";
    }
    public bool Running=>core!=null;
    public bool Failed=>core is {HasExited:true};
    public static NetworkInterface Adapter()=>NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name==Device);
    static ProcessStartInfo Tool(string name,params string[] args){
        var info=new ProcessStartInfo(Path.Combine(Store.Tools,name+".exe")){
            WorkingDirectory=Store.Tools,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(string key in info.Environment.Keys.Where(k=>k.StartsWith("ET_",StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(key);
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return info;
    }
    static Process Spawn(ProcessStartInfo info,Action<string> receive=null){
        var child=new Process{StartInfo=info};
        child.OutputDataReceived+=(_,e)=>{if(e.Data!=null)receive?.Invoke(e.Data);};
        child.Start();
        info.Environment.Remove("ET_NETWORK_SECRET");
        child.BeginOutputReadLine();child.BeginErrorReadLine();
        return child;
    }
    static int FreePort(){
        using var s=new TcpListener(IPAddress.Loopback,0);
        s.Start();return ((IPEndPoint)s.LocalEndpoint).Port;
    }
    public async Task Start(Profile p){
        p.Validate();
        var proto=p.Dual?"udp":p.Protocol.ToLowerInvariant();
        lifetime=new();
        var ct=lifetime.Token;
        try{
        var room=p.Hosted?await DirectoryClient.Sync(p,"","",ct):null;
        ct.ThrowIfCancellationRequested();
        RoomId=room?.RoomId??"";
        portal="127.0.0.1:"+FreePort();
        var args=new List<string>{"--network-name","LinkNat-1","--private-mode","true","--enable-encryption","true",
            "--disable-ipv6","true","--bind-device","false","--dev-name",Device,"--hostname",p.Device,
            "--rpc-portal",portal,"--default-protocol",proto,"--disable-sym-hole-punching","true",
            "--disable-p2p","false","--disable-relay-data","false","--accept-dns","false"};
        if(!p.Dual)args.AddRange(new[]{"--disable-"+(proto=="tcp"?"udp":"tcp")+"-hole-punching","true"});
        var protocols=p.Dual?new[]{"udp","tcp"}:new[]{proto};
        var urls=new HashSet<string>();
        if(p.Listen){
            args.AddRange(new[]{"-i","10.78.0."+(room?.Id??1)+"/24","-l"});
            foreach(var scheme in protocols)args.Add(scheme+"://0.0.0.0:"+p.Port);
            if(room!=null)urls.UnionWith(room.Peers.Where(Allowed));
        }else{
            args.AddRange(new[]{"--dhcp","10.78.0.0/24","--no-listener"});
            foreach(var scheme in protocols)urls.Add(scheme+"://"+(scheme=="udp"?p.Udp:p.Endpoint));
        }
        bool Allowed(string url)=>p.Dual||url.StartsWith(proto+"://");
        if(urls.Count>0){args.Add("-p");args.AddRange(urls);}
        for(int attempt=0;attempt<2;attempt++){
            ct.ThrowIfCancellationRequested();
            var info=Tool("easytier-core",args.ToArray());
            info.Environment["ET_NETWORK_SECRET"]=room?.Key??p.Secret();
            core=Spawn(info);
            // Windows may still be releasing the previous Wintun device.
            for(int n=0;n<80;n++){
                await Task.Delay(250,ct);
                if(Failed){
                    if(n<8)throw new IOException("网络核心启动失败，请检查端口占用和虚拟网卡驱动。");
                    break;
                }
                if(Adapter()?.OperationalStatus==OperationalStatus.Up)break;
            }
            if(!Failed&&Adapter()?.OperationalStatus==OperationalStatus.Up)break;
            if(attempt==1)throw new IOException("重试后虚拟网卡仍未就绪，请检查 Wintun 驱动和管理员权限。");
            if(!core.HasExited){
                try{core.Kill(true);}catch(InvalidOperationException) when(core.HasExited){}
                await core.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(5),ct);
            }
            core.Dispose();core=null;
            await Task.Delay(2000,ct);
        }
            if(!p.Listen)return;
            if(protocols.Contains("tcp"))_=MaintainTcp(p,ct);
            if(protocols.Contains("udp")){
                var bridge=udpMap=new UdpBridge();
                _=Task.Run(()=>bridge.Run(p.Port,ct),ct);
            }
            if(room!=null)_=Refresh(p,room,urls,Allowed,ct);
        }catch{Stop();throw;}
    }
    async Task MaintainTcp(Profile p,CancellationToken ct){
        while(!ct.IsCancellationRequested){
            using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
            try{
                tcp="";
                try{tcpMap=MapTcp(p,attempt.Token);}
                catch(System.ComponentModel.Win32Exception){tcpMap=null;}
                long deadline=Environment.TickCount64+15000;
                while(Environment.TickCount64<deadline){
                    await Task.Delay(500,ct);
                    if(Tcp!="")deadline=Environment.TickCount64+15000;
                }
                attempt.Cancel();
                if(tcpMap is {HasExited:false})tcpMap.Kill(true);
                tcpMap?.Dispose();tcpMap=null;
            }catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
            catch(InvalidOperationException) when(tcpMap is {HasExited:true}){tcpMap.Dispose();tcpMap=null;}
        }
    }
    Process MapTcp(Profile p,CancellationToken ct){
            var mapArgs=new List<string>{"-4","-s","turn.cloudflare.com","-k","20","-b","0",
                "-t","127.0.0.1","-p",p.Port.ToString()};
            mapArgs.AddRange(new[]{"-h","example.com"});
            return Spawn(Tool("natmap",mapArgs.ToArray()),line=>{
                var parts=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if(parts.Length>=5&&parts[4]=="tcp"){
                    var mapped=IPAddress.TryParse(parts[0],out var ip)&&UdpBridge.PublicIPv4(ip)&&
                        ushort.TryParse(parts[1],out var port)&&port>0?ip+":"+port:"";
                    if(!ct.IsCancellationRequested)tcp=mapped;
                }
            });
    }
    async Task Refresh(Profile p,Room initial,HashSet<string> urls,Func<string,bool> allowed,CancellationToken ct){
        SyncState="已加入 · 等待映射";
        int wait=initial.Peers.Length==0?15:2;
        string sentTcp="",sentUdp="";
        while(!ct.IsCancellationRequested){
            try{
                for(int i=0;i<wait;i++){
                    await Task.Delay(1000,ct);
                    if(Tcp!=sentTcp||Udp!=sentUdp)break;
                }
                var current=await DirectoryClient.Sync(p,sentTcp=Tcp,sentUdp=Udp,ct);
                ct.ThrowIfCancellationRequested();
                if(initial.Key!=current.Key||initial.Id!=current.Id){SyncState="网络已更新，请重新启动";return;}
                var next=current.Peers.Where(allowed).ToHashSet();
                foreach(var url in next.Except(urls).Concat(urls.Except(next)).ToArray()){
                    ct.ThrowIfCancellationRequested();
                    bool add=next.Contains(url);
                    using var cli=Process.Start(Tool("easytier-cli","-p",portal,"connector",add?"add":"remove",url));
                    cli.BeginOutputReadLine();cli.BeginErrorReadLine();
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(3000);
                    try{await cli.WaitForExitAsync(timeout.Token);}
                    catch(OperationCanceledException){if(!cli.HasExited)cli.Kill();throw;}
                    if(cli.ExitCode!=0)throw new IOException();
                    if(add)urls.Add(url);else urls.Remove(url);
                }
                SyncState=current.Relay?"已同步 · 中转可用":"已同步 · 中转关闭";
                wait=next.Count==0?15:12;
            }catch(Exception ex){
                if(ct.IsCancellationRequested)return;
                SyncState=ex is IOException && ex.Message.Contains("邀请码")?"邀请码失效":"同步失败 · 正在重试";
                wait=15;
            }
        }
    }
    public async Task<(int,List<Peer>)> Read(){
        using var cli=Process.Start(Tool("easytier-cli","-p",portal,"-v","-o","json","peer"));
        var output=cli.StandardOutput.ReadToEndAsync();
        var error=cli.StandardError.ReadToEndAsync();
        using var timeout=new System.Threading.CancellationTokenSource(3000);
        try{await cli.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){if(!cli.HasExited)cli.Kill();throw new IOException("节点查询超时");}
        await error;
        if(cli.ExitCode!=0)throw new IOException("暂时无法查询节点");
        var local=Adapter()?.GetIPProperties().UnicastAddresses.Select(a=>a.Address)
            .FirstOrDefault(a=>a.ToString().StartsWith("10.78.0."))?.GetAddressBytes()[3]??0;
        return (local,ParsePeers(await output));
    }
    internal static List<Peer> ParsePeers(string json){
        using var doc=JsonDocument.Parse(json);
        var peers=new List<Peer>();
        foreach(var entry in doc.RootElement.EnumerateArray()){
            if(!entry.TryGetProperty("route",out var route)||!route.TryGetProperty("ipv4_addr",out var ip)
                ||!ip.TryGetProperty("address",out var addr)||!addr.TryGetProperty("addr",out var raw)
                ||!uint.TryParse(raw.ToString(),out var value)||(value>>8)!=0x0a4e00)continue;
            int id=(byte)value;
            var name=route.TryGetProperty("hostname",out var host)?host.ToString():"";
            var types=new HashSet<string>();
            var member=new Peer(name,id,"10.78.0."+id,"经中转",-1);
            long delay=-1;
            if(entry.TryGetProperty("peer",out var peer)&&peer.ValueKind==JsonValueKind.Object&&peer.TryGetProperty("conns",out var links)){
                foreach(var link in links.EnumerateArray()){
                    string protocol=link.TryGetProperty("tunnel",out var tunnel)&&tunnel.TryGetProperty("tunnel_type",out var type)
                        ?type.ToString().ToUpperInvariant():"未知";
                    types.Add(protocol);
                    if(!link.TryGetProperty("stats",out var stats)||!link.TryGetProperty("conn_id",out var key))continue;
                    long Number(string field)=>stats.TryGetProperty(field,out var v)&&long.TryParse(v.ToString(),out var n)?n:0;
                    member.Links[key.ToString()]=(Number("tx_bytes"),Number("rx_bytes"));
                    var us=Number("latency_us");
                    member.Channels[key.ToString()]=new ChannelStats{Protocol=protocol,Micros=us};
                    if(us>0&&(delay<0||us<delay))delay=us;
                }
            }
            if(delay<0&&route.TryGetProperty("path_latency",out var path)&&long.TryParse(path.ToString(),out var ms)&&ms>0)delay=ms*1000;
            peers.Add(member with {Route=types.Count>0?string.Join("+",types)+" 直连":"经中转",Delay=delay<0?-1:(delay+500)/1000});
        }
        return peers;
    }
    public void Stop(){
        StopSpeed();
        speedPeers=Array.Empty<string>();
        lifetime?.Cancel();lifetime?.Dispose();lifetime=null;SyncState="";RoomId="";
        foreach(var child in new[]{tcpMap,core}){
            if(child==null)continue;
            try{if(!child.HasExited){child.Kill(true);child.WaitForExit(2000);}}
            catch(InvalidOperationException){}
            child.Dispose();
        }
        tcpMap=core=null;udpMap=null;tcp="";
    }
}
