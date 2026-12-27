using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;

[assembly: System.Reflection.AssemblyVersion("0.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.5.0.0")]

class PalRelay {
    class Peer {
        public UdpClient Tunnel;
        public long Last;
    }
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static readonly Dictionary<IPEndPoint,Peer> peers = new Dictionary<IPEndPoint,Peer>();
    static UdpClient Open(IPEndPoint ep) {
        var u = new UdpClient(ep);
        // Ignore asynchronous Windows ICMP port-unreachable notifications.
        u.Client.IOControl(unchecked((int)0x9800000C),new byte[4],null);
        return u;
    }
    static string Mapping(byte[] b,byte[] q) {
        if (b.Length<32 || b[0]!=1 || b[1]!=1 || !b.Skip(4).Take(16).SequenceEqual(q.Skip(4))) return null;
        for(int i=20;i+4<=b.Length;) {
            int len=256*b[i+2]+b[i+3];
            if(i+4+len>b.Length) break;
            if(b[i]==0 && b[i+1]==32 && len==8 && b[i+5]==1) {
                int port=(256*b[i+6]+b[i+7])^0x2112;
                var ip=new byte[4];
                for(int j=0;j<4;j++) ip[j]=(byte)(b[i+8+j]^q[4+j]);
                return new IPAddress(ip)+":"+port;
            }
            i+=4+((len+3)&~3);
        }
        return null;
    }
    static void Main() {
        var stun = new IPEndPoint(Dns.GetHostAddresses("turn.cloudflare.com").First(a=>a.AddressFamily==AddressFamily.InterNetwork),3478);
        using(var outside=Open(new IPEndPoint(IPAddress.Any,51821))) {
            long next=0, last=0;
            string mapped=null;
            var q=new byte[20]{0,1,0,0,33,18,164,66,0,0,0,0,0,0,0,0,0,0,0,0};
            var read=new List<Socket>();
            while(true) {
                long now=clock.ElapsedMilliseconds;
                if(now>=next) {
                    foreach(var key in peers.Where(p=>now-p.Value.Last>180000).Select(p=>p.Key).ToArray()){
                        peers[key].Tunnel.Close();
                        peers.Remove(key);
                    }
                    if(now-last>35000) {Console.WriteLine("STUN unavailable");mapped=null;}
                    Array.Copy(Guid.NewGuid().ToByteArray(),0,q,8,12);
                    outside.Send(q,q.Length,stun);
                    next=now+10000;
                }
                read.Clear();
                read.Add(outside.Client);
                foreach(var p in peers.Values) read.Add(p.Tunnel.Client);
                Socket.Select(read,null,null,500000);
                IPEndPoint src=null;
                foreach(var pair in peers) {
                    var u=pair.Value.Tunnel;
                    if(!read.Contains(u.Client)) continue;
                    var reply=u.Receive(ref src);
                    outside.Send(reply,reply.Length,pair.Key);
                }
                if(!read.Contains(outside.Client)) continue;
                byte[] b=outside.Receive(ref src);
                if(src.Equals(stun)) {
                    string addr=Mapping(b,q);
                    if(addr!=null) {
                        last=now;
                        if(addr!=mapped) Console.WriteLine("Endpoint = "+addr);
                        mapped=addr;
                    }
                    continue;
                }
                if(b.Length<32 || b.Length>2048 || b[0]<1 || b[0]>4 || b[1]!=0 || b[2]!=0 || b[3]!=0) continue;
                Peer peer;
                if(!peers.TryGetValue(src,out peer)) {
                    if(peers.Count>=32 || b[0]!=1 || b.Length!=148) continue;
                    // A distinct loopback port keeps WireGuard's return path unique per endpoint.
                    peer=new Peer{Tunnel=Open(new IPEndPoint(IPAddress.Loopback,0))};
                    peer.Tunnel.Connect(IPAddress.Loopback,51820);
                    peers.Add(src,peer);
                }
                peer.Last=now;
                peer.Tunnel.Send(b,b.Length);
            }
        }
    }
}
