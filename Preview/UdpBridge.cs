using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LinkNat;

// Keep the STUN mapping and EasyTier traffic on one socket, including on Windows.
sealed class UdpBridge {
    volatile string endpoint="";
    public string Endpoint=>endpoint;
    internal static bool PublicIPv4(IPAddress ip){
        var b=ip.GetAddressBytes();
        if(b.Length!=4)return false;
        return b[0] switch{
            0 or 10 or 127 or >=224=>false,
            100=>b[1] is <64 or >127,
            169=>b[1]!=254,
            172=>b[1] is <16 or >31,
            192=>b[1]!=168&&!(b[1]==0&&b[2] is 0 or 2)&&!(b[1]==88&&b[2]==99),
            198=>b[1] is not (18 or 19)&&!(b[1]==51&&b[2]==100),
            203=>b[1]!=0||b[2]!=113,
            _=>true
        };
    }
    static UdpClient Open(IPAddress address){
        var client=new UdpClient(new IPEndPoint(address,0));
        try{
            client.Client.ReceiveBufferSize=1024*1024;
            client.Client.IOControl(unchecked((int)0x9800000C),new byte[4],null);
            return client;
        }catch{client.Dispose();throw;}
    }
    static string Mapping(byte[] b,byte[] request){
        if(b.Length<32||b[0]!=1||b[1]!=1||!b.AsSpan(4,16).SequenceEqual(request.AsSpan(4)))return null;
        for(int i=20;i+4<=b.Length;){
            int len=256*b[i+2]+b[i+3];
            if(i+4+len>b.Length)break;
            if(b[i]==0&&b[i+1]==32&&len==8&&b[i+5]==1){
                int port=(256*b[i+6]+b[i+7])^0x2112;
                var ip=new byte[4];
                for(int j=0;j<4;j++)ip[j]=(byte)(b[i+8+j]^request[4+j]);
                var address=new IPAddress(ip);
                return port>0&&PublicIPv4(address)?address+":"+port:"";
            }
            i+=4+((len+3)&~3);
        }
        return null;
    }
    public async Task Run(int port,CancellationToken ct){
        int attempt=0;
        while(!ct.IsCancellationRequested){
            try{
                var ips=await Dns.GetHostAddressesAsync("turn.cloudflare.com",AddressFamily.InterNetwork,ct);
                if(ips.Length>0){Forward(port,new IPEndPoint(ips[attempt++%ips.Length],3478),ct);continue;}
            }catch(SocketException){}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
            finally{endpoint="";}
            await Task.Delay(15000,ct);
        }
    }
    internal void Forward(int port,IPEndPoint stun,CancellationToken ct){
        using var outside=Open(IPAddress.Any);
        var peers=new Dictionary<IPEndPoint,(UdpClient Local,long Last)>();
        var read=new List<Socket>();
        var request=new byte[20]{0,1,0,0,33,18,164,66,0,0,0,0,0,0,0,0,0,0,0,0};
        long next=0,last=Environment.TickCount64,retry=last+15000;
        try{
            while(!ct.IsCancellationRequested){
                long now=Environment.TickCount64;
                if(endpoint==""&&now>=retry)return;
                if(now>=next){
                    foreach(var key in peers.Where(p=>now-p.Value.Last>90000).Select(p=>p.Key).ToArray()){
                        peers[key].Local.Dispose();peers.Remove(key);
                    }
                    if(endpoint!=""&&now-last>35000){endpoint="";retry=now+15000;}
                    RandomNumberGenerator.Fill(request.AsSpan(8));
                    outside.Send(request,request.Length,stun);
                    next=now+(endpoint==""?3000:10000);
                }
                read.Clear();read.Add(outside.Client);
                foreach(var peer in peers.Values)read.Add(peer.Local.Client);
                Socket.Select(read,null,null,200000);
                if(ct.IsCancellationRequested)return;
                IPEndPoint src=null;
                foreach(var (remote,peer) in peers){
                    if(!read.Contains(peer.Local.Client))continue;
                    for(int i=0;i<32;i++){
                        var reply=peer.Local.Receive(ref src);
                        outside.Send(reply,reply.Length,remote);
                        if(peer.Local.Available==0)break;
                    }
                }
                if(!read.Contains(outside.Client))continue;
                for(int i=0;i<32;i++){
                    var data=outside.Receive(ref src);
                    if(src.Equals(stun)){
                        var mapped=Mapping(data,request);
                        if(mapped==""){
                            if(endpoint!="")retry=now+15000;
                            endpoint="";next=retry;
                        }else if(mapped!=null){endpoint=mapped;last=Environment.TickCount64;}
                    }else if(data.Length is >0 and <=2048){
                        // One loopback socket per remote preserves the core's return path.
                        if(!peers.TryGetValue(src,out var peer)&&peers.Count<64){
                            peer.Local=Open(IPAddress.Loopback);
                            try{peer.Local.Connect(IPAddress.Loopback,port);}
                            catch{peer.Local.Dispose();throw;}
                        }
                        if(peer.Local!=null){
                            peers[src]=(peer.Local,now);
                            peer.Local.Send(data,data.Length);
                        }
                    }
                    if(outside.Available==0)break;
                }
            }
        }finally{foreach(var peer in peers.Values)peer.Local.Dispose();}
    }
}
