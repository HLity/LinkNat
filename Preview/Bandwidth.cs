using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace LinkNat;

// Masks 1..15 retain the original transfer protocol. 16/32 are echo probes;
// bit 64 negotiates five paced UDP windows before selective retransmission.
internal static class Bandwidth {
    const int Port=37861,Blocks=10000,Payload=1000,Bytes=Blocks*Payload;
    const int Samples=12,Window=2000;
    internal static int TestMask(int index)=>(1<<index)|(index is 2 or 3?64:0);
#if DEBUG
    internal static bool SimulateLoss;
#endif
    static string Probe(NetworkStream stream,UdpClient udp,int key,bool initiator,CancellationToken ct){
        if(!initiator){
            if(udp==null){
                for(int n=1;n<=Samples;n++){Expect(stream,n);stream.WriteByte((byte)n);}
            }else{
                var until=Stopwatch.StartNew();
                IPEndPoint src=null;
                while(!stream.DataAvailable&&until.Elapsed.TotalSeconds<20){
                    ct.ThrowIfCancellationRequested();
                    try{
                        var msg=udp.Receive(ref src);
                        if(msg.Length==5&&BinaryPrimitives.ReadInt32BigEndian(msg)==key)udp.Send(msg,msg.Length);
                    }catch(SocketException e) when(e.SocketErrorCode==SocketError.TimedOut){}
                }
                Expect(stream,0);
            }
            return "";
        }
        var values=new List<double>();
        var packet=new byte[5];
        BinaryPrimitives.WriteInt32BigEndian(packet,key);
        for(int n=1;n<=Samples;n++){
            ct.ThrowIfCancellationRequested();
            packet[4]=(byte)n;
            var timer=Stopwatch.StartNew();
            if(udp==null){
                stream.WriteByte((byte)n);Expect(stream,n);
                values.Add(timer.Elapsed.TotalMilliseconds);
            }else{
                udp.Send(packet,packet.Length);
                IPEndPoint src=null;
                while(timer.ElapsedMilliseconds<1000){
                    ct.ThrowIfCancellationRequested();
                    try{
                        if(!udp.Receive(ref src).AsSpan().SequenceEqual(packet))continue;
                        values.Add(timer.Elapsed.TotalMilliseconds);break;
                    }catch(SocketException e) when(e.SocketErrorCode==SocketError.TimedOut){}
                }
            }
            Thread.Sleep(45);
        }
        if(udp!=null)stream.WriteByte(0);
        if(values.Count==0)return "无应答 · 0/12";
        var jitter=values.Count<2?"—":values.Zip(values.Skip(1),(a,b)=>Math.Abs(a-b)).Average().ToString("0.0");
        return $"平均 {values.Average():F1} · 最低 {values.Min():F1} · 最高 {values.Max():F1} · 抖动 {jitter} ms · {values.Count}/{Samples}";
    }
    static void Expect(Stream stream,int value){
        if(stream.ReadByte()!=value)throw new IOException("对端未确认测速数据");
    }
    internal static async Task Serve(IPAddress local,Func<IPAddress,bool> allowed,CancellationToken ct){
        var listener=new TcpListener(local,Port);
        listener.Start(2);
        try{
            while(true){
                using var client=await listener.AcceptTcpClientAsync(ct);
                if(!allowed(((IPEndPoint)client.Client.RemoteEndPoint).Address))continue;
                using var session=CancellationTokenSource.CreateLinkedTokenSource(ct);
                session.CancelAfter(TimeSpan.FromMinutes(4));
                try{await Task.Run(()=>Exchange(client,0,null,session.Token),session.Token);}
                catch(Exception e) when(e is IOException or SocketException or ObjectDisposedException or OperationCanceledException){
                    ct.ThrowIfCancellationRequested();
                }
            }
        }finally{listener.Stop();}
    }
    internal static async Task Run(IPAddress local,IPAddress remote,int mask,Action<int,string> report,CancellationToken ct){
        using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);
        connect.CancelAfter(8000);
        for(int attempt=0;;attempt++){
            using var client=new TcpClient(new IPEndPoint(local,0));
            try{await client.ConnectAsync(remote,Port,connect.Token);}
            catch(SocketException e) when(attempt<3&&e.SocketErrorCode==SocketError.ConnectionRefused){
                await Task.Delay(750,ct);continue;
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){
                throw new TimeoutException("连接超时，请检查对端版本和虚拟网卡 TCP 37861 入站规则");
            }
            await Task.Run(()=>Exchange(client,mask,report,ct),ct);
            return;
        }
    }
    static void Exchange(TcpClient client,int mask,Action<int,string> report,CancellationToken ct){
        client.NoDelay=true;
        client.ReceiveTimeout=client.SendTimeout=15000;
        using var stream=client.GetStream();
        using var stop=ct.Register(client.Dispose);
        bool initiator=mask!=0;
        var header=new byte[]{76,78,84,1,(byte)mask,0,0,0,0};
        if(initiator){
            RandomNumberGenerator.Fill(header.AsSpan(5));
            stream.Write(header);
        }else{
            var request=new byte[9];stream.ReadExactly(request);
            if(!request.AsSpan(0,4).SequenceEqual(header.AsSpan(0,4))||request[4] is not (>=1 and <=15 or 16 or 32 or 68 or 72))
                throw new IOException("测速请求无效");
            header=request;mask=header[4];
        }
        bool paced=(mask&64)!=0;
        using var udp=(mask&44)!=0?new UdpClient((IPEndPoint)client.Client.LocalEndPoint):null;
        if(udp!=null){
            udp.Client.ReceiveBufferSize=4*1024*1024;
            udp.Client.ReceiveTimeout=paced||mask==32?20:100;
            udp.Connect((IPEndPoint)client.Client.RemoteEndPoint);
        }
        if(initiator){
            try{Expect(stream,1);}
            catch(IOException) when(mask>=16){throw new IOException("对端未确认新版测试，请检查两端是否均已更新至 1.4.0");}
        }else stream.WriteByte(1);
        if(mask is 16 or 32){
            int index=mask==16?4:5;
            report?.Invoke(index,"测试中…");
            var result=Probe(stream,udp,BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5)),initiator,ct);
            report?.Invoke(index,result);
            return;
        }
        for(int i=0;i<4;i++){
            if((mask&(1<<i))==0)continue;
            bool send=initiator==(i%2==0);
            report?.Invoke(i,"测试中…");
            byte[] data=new byte[i<2?50000:Payload+8];
            if(send)RandomNumberGenerator.Fill(data);
            var tag=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5))^i;
            var clock=Stopwatch.StartNew();
            int retries=0,missing=0;
            if(i<2){
                for(int n=0;n<Bytes;n+=data.Length){
                    if(send)stream.Write(data);else stream.ReadExactly(data);
                }
                if(send)Expect(stream,2);else stream.WriteByte(2);
            }else{
                var received=new byte[Blocks];
                int total=0,rate=4000;
                for(int pass=0;pass<24;pass++){
                    ct.ThrowIfCancellationRequested();
                    if(clock.Elapsed.TotalSeconds>90)throw new IOException("UDP 测试超时");
                    int start=paced&&pass<5?pass*Window:0;
                    int limit=paced&&pass<5?start+Window:Blocks;
                    if(send){
                        BinaryPrimitives.WriteInt32BigEndian(data,tag);
                        int count=0;
                        var pace=Stopwatch.StartNew();
                        for(int n=start;n<limit;n++){
                            if(received[n]!=0)continue;
#if DEBUG
                            if(SimulateLoss&&paced&&((pass==0&&n<25)||(pass==5&&n<5)))continue;
#endif
                            ct.ThrowIfCancellationRequested();
                            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4),n);
                            udp.Send(data,data.Length);
                            if(++count%16==0){
                                double delay=count*1000d/rate-pace.Elapsed.TotalMilliseconds;
                                if(delay>0)Thread.Sleep((int)Math.Ceiling(delay));
                            }
                        }
                        stream.WriteByte(3);stream.ReadExactly(received);
                        total=received.Count(b=>b==1);
                    }else{
                        long end=long.MaxValue;
                        IPEndPoint source=null;
                        while(total<limit&&clock.ElapsedMilliseconds<end){
                            ct.ThrowIfCancellationRequested();
                            if(clock.Elapsed.TotalSeconds>90)throw new IOException("UDP 测试超时");
                            if(end==long.MaxValue&&client.Client.Poll(0,SelectMode.SelectRead)){
                                Expect(stream,3);end=clock.ElapsedMilliseconds+(paced?100:200);
                            }
                            try{
                                var packet=udp.Receive(ref source);
                                if(packet.Length!=Payload+8||BinaryPrimitives.ReadInt32BigEndian(packet)!=tag)continue;
                                int n=BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(4));
                                if((uint)n<Blocks&&received[n]==0){received[n]=1;total++;}
                            }catch(SocketException e) when(e.SocketErrorCode==SocketError.TimedOut){}
                        }
                        if(end==long.MaxValue)Expect(stream,3);
                        stream.Write(received);
                    }
                    if(paced){
                        int lost=0;
                        for(int n=start;n<limit;n++)if(received[n]!=1)lost++;
                        if(pass<5)missing+=lost;
                        rate=lost>20?Math.Max(500,rate/2):lost>0?Math.Max(500,rate*4/5):Math.Min(32000,rate*3/2);
                        if(pass<4&&(pass==0||total>0))continue;
                    }
                    if(total==Blocks)break;
                    if(total==0&&pass>=1)throw new IOException("UDP 无响应");
                    retries+=Blocks-total;
                }
                if(total!=Blocks)throw new IOException("UDP 数据未收齐");
            }
            double seconds=clock.Elapsed.TotalSeconds;
            var elapsed=seconds<.1?$"{seconds*1000:F1} ms":$"{seconds:F2} 秒";
            report?.Invoke(i,$"{elapsed} · {10/seconds:F2} MB/s"+(paced?$" · 首轮丢包 {missing/100d:F2}%":"")+(paced||retries>0?$" · 重传 {retries} 包":""));
        }
    }
}
