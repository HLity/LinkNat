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
    Process core,tcpMap,udpMap;
    string portal;
    volatile string tcp="",udp="";
    public string Tcp=>tcpMap is {HasExited:false}?tcp:"";
    public string Udp=>udpMap is {HasExited:false}?udp:"";
    public string Endpoint=>Tcp==""?Udp:Udp==""?Tcp:"TCP "+Tcp+"\nUDP "+Udp;
    public string SyncState {get;private set;}="";
    CancellationTokenSource lifetime;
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
        var proto=p.Dual?"tcp":p.Protocol.ToLowerInvariant();
        lifetime=new();
        var ct=lifetime.Token;
        try{
        var room=p.Hosted?await DirectoryClient.Sync(p,"","",ct):null;
        ct.ThrowIfCancellationRequested();
        portal="127.0.0.1:"+FreePort();
        var args=new List<string>{"--network-name","LinkNat-1","--private-mode","true","--enable-encryption","true",
            "--disable-ipv6","true","--bind-device","false","--dev-name",Device,"--hostname",p.Device,
            "--rpc-portal",portal,"--default-protocol",proto,"--disable-sym-hole-punching","true",
            "--accept-dns","false"};
        if(!p.Dual)args.AddRange(new[]{"--disable-"+(proto=="tcp"?"udp":"tcp")+"-hole-punching","true"});
        var protocols=p.Dual?new[]{"tcp","udp"}:new[]{proto};
        var urls=new HashSet<string>();
        if(p.Listen){
            args.AddRange(new[]{"-i","10.78.0."+(room?.Id??1)+"/24","-l"});
            foreach(var scheme in protocols)args.Add(scheme+"://0.0.0.0:"+p.Port);
            if(room!=null)urls.UnionWith(room.Peers.Where(Allowed));
        }else{
            args.AddRange(new[]{"--dhcp","10.78.0.0/24","--no-listener"});
            foreach(var scheme in protocols)urls.Add(scheme+"://"+(scheme=="udp"&&p.Dual?p.Udp:p.Endpoint));
        }
        bool Allowed(string url)=>p.Dual||url.StartsWith(proto+"://");
        if(urls.Count>0){args.Add("-p");args.AddRange(urls);}
        var info=Tool("easytier-core",args.ToArray());
        info.Environment["ET_NETWORK_SECRET"]=room?.Key??p.Secret();
            core=Spawn(info);
            for(int n=0;n<50;n++){
                await Task.Delay(250,ct);
                if(Failed)throw new IOException("网络核心启动失败，请检查端口占用和虚拟网卡驱动。");
                if(Adapter()!=null)break;
                if(n==49)throw new IOException("虚拟网卡未就绪，请检查 Wintun 驱动和管理员权限。");
            }
            if(!p.Listen)return;
            foreach(var scheme in protocols){
                var map=Map(scheme,p,ct);
                if(scheme=="tcp")tcpMap=map;else udpMap=map;
            }
            if(room!=null)_=Refresh(p,room,urls,Allowed,ct);
        }catch{Stop();throw;}
    }
    Process Map(string proto,Profile p,CancellationToken ct){
            var mapArgs=new List<string>{"-4","-s","turn.cloudflare.com","-k","20","-b","0",
                "-t","127.0.0.1","-p",p.Port.ToString()};
            if(proto=="udp")mapArgs.Add("-u");
            else mapArgs.AddRange(new[]{"-h","example.com"});
            return Spawn(Tool("natmap",mapArgs.ToArray()),line=>{
                var parts=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if(!ct.IsCancellationRequested&&parts.Length>=5&&parts[4]==proto&&IPAddress.TryParse(parts[0],out var ip)&&
                    ip.AddressFamily==AddressFamily.InterNetwork&&ushort.TryParse(parts[1],out var port)&&port>0){
                    if(proto=="tcp")tcp=ip+":"+port;else udp=ip+":"+port;
                }
            });
    }
    async Task Refresh(Profile p,Room initial,HashSet<string> urls,Func<string,bool> allowed,CancellationToken ct){
        SyncState="已加入 · 等待映射";
        int wait=2;
        while(!ct.IsCancellationRequested){
            try{
                await Task.Delay(wait*1000,ct);
                var current=await DirectoryClient.Sync(p,Tcp,Udp,ct);
                ct.ThrowIfCancellationRequested();
                if(initial.Key!=current.Key||initial.Id!=current.Id){SyncState="网络已更新，请重新启动";return;}
                var next=current.Peers.Where(allowed).ToHashSet();
                foreach(var url in urls.Except(next).Concat(next.Except(urls)).ToArray()){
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
                wait=12;
            }catch(Exception ex){
                if(ct.IsCancellationRequested)return;
                SyncState=ex is IOException && ex.Message.Contains("邀请码")?"邀请码失效":"同步失败 · 正在重试";
                wait=20;
            }
        }
    }
    public async Task<(int,List<Peer>)> Read(){
        using var cli=Process.Start(Tool("easytier-cli","-p",portal,"-o","json","peer"));
        var output=cli.StandardOutput.ReadToEndAsync();
        var error=cli.StandardError.ReadToEndAsync();
        using var timeout=new System.Threading.CancellationTokenSource(3000);
        try{await cli.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){if(!cli.HasExited)cli.Kill();throw new IOException("节点查询超时");}
        await error;
        if(cli.ExitCode!=0)throw new IOException("暂时无法查询节点");
        using var doc=JsonDocument.Parse(await output);
        var peers=new List<Peer>();int local=0;
        foreach(var entry in doc.RootElement.EnumerateArray()){
            string Get(string key)=>entry.TryGetProperty(key,out var field)?field.ToString():"";
            var ip=Get("ipv4");
            if(!ip.StartsWith("10.78.0.")||!IPAddress.TryParse(ip,out var parsed))continue;
            int id=parsed.GetAddressBytes()[3];
            if(Get("cost")=="Local"){local=id;continue;}
            var route=Get("cost")=="p2p"?Get("tunnel_proto").ToUpperInvariant()+" 直连":"经中转";
            long delay=double.TryParse(Get("lat_ms"),NumberStyles.Float,CultureInfo.InvariantCulture,out var ms)?(long)Math.Round(ms):-1;
            peers.Add(new Peer(Get("hostname"),id,ip,route,delay));
        }
        return (local,peers);
    }
    public void Stop(){
        lifetime?.Cancel();lifetime?.Dispose();lifetime=null;SyncState="";
        foreach(var child in new[]{tcpMap,udpMap,core}){
            if(child==null)continue;
            try{if(!child.HasExited){child.Kill(true);child.WaitForExit(2000);}}
            catch(InvalidOperationException){}
            child.Dispose();
        }
        tcpMap=udpMap=core=null;tcp=udp="";
    }
}
