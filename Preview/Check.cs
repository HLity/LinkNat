#if DEBUG
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LinkNat;
public partial class Shell {
    async void PreviewCheck(object sender,EventArgs e){
        ContentRendered-=PreviewCheck;
        timer.Stop();
        var report=Path.Combine(Store.Data,"report.txt");
        void Record(string line)=>File.AppendAllText(report,line+Environment.NewLine);
        async Task Capture(string name){
            await Task.Delay(250);UpdateLayout();
            var bmp=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(Frame);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var output=File.Create(Path.Combine(Store.Data,name+".png"));encoder.Save(output);
        }
        try{
            Frame.Background=B("Surface");
            if(Environment.GetCommandLineArgs().Contains("--offline-check")){
                var profile=new Profile{Name="LinkNat Test",Device="Local",Id=1};
                store.Profiles.Clear();store.Profiles.Add(profile);store.Index=0;
                profile.Peers=Tunnel.ParsePeers("""
                    [{"route":{"ipv4_addr":{"address":{"addr":172883970}},"hostname":"Test"},
                    "peer":{"conns":[{"conn_id":"1","stats":{"tx_bytes":"2000","rx_bytes":"3000","latency_us":"30000"},"tunnel":{"tunnel_type":"tcp"}}]}},
                    {"route":{"ipv4_addr":{"address":{"addr":172883971}},"hostname":"Relay"}}]
                    """);
                session.Sample(profile,"");session.Sample(profile,"");
                var first=profile.Peers.First();
                if(first.Address!="10.78.0.2"||first.Delay!=30||profile.Traffic[MemberKey(first)].Up!=2000)throw new Exception("duplicate");
                first.Links["1"]=(2300,4000);session.Sample(profile,"");
                first.Links["1"]=(10,20);session.Sample(profile,"");
                if(profile.Traffic[MemberKey(first)].Down!=4020)throw new Exception("reset");
                session=new();session.Sample(profile,"");
                if(session.Totals[MemberKey(first)].Down!=20||profile.Traffic[MemberKey(first)].Down!=4040)throw new Exception("restart");
                store.Save();
                var restored=System.Text.Json.JsonSerializer.Deserialize<Store>(File.ReadAllText(Path.Combine(Store.Data,"networks-v2.json")));
                if(restored.Current().Traffic[MemberKey(first)].Down!=4040||restored.Current().Peers.Count!=0)throw new Exception("persistence");
                ShowPage(0);await Capture("overview");
                profile.Peers.RemoveAt(1);
                ShowPage(3);await Capture("diagnostics");
                first.Channels["1"].Up=32768;first.Channels["1"].Down=65536;
                first.Channels["2"]=new ChannelStats{Protocol="UDP",Micros=9100,Up=120,Down=200};
                ShowPage(2);Expand(first);
                if(Environment.GetCommandLineArgs().Contains("--meter-check")){
                    var local=System.Net.IPAddress.Loopback;
                    using var timeout=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
                    bool java=Environment.GetCommandLineArgs().Contains("--java-peer");
                    var listener=java?Task.CompletedTask:Bandwidth.Serve(local,local.Equals,timeout.Token);
                    Bandwidth.SimulateLoss=Environment.GetCommandLineArgs().Contains("--simulate-loss");
                    var activePeer=first with {Name="Test"};
                    var baseline=new Peer("Test",2,first.Address,"TCP 直连",30);
                    baseline.Links["1"]=(0,0);
                    activePeer.Links["1"]=(10000000,10000000);
                    if(PathLabel(baseline,activePeer,0)!="主要隧道 · TCP")throw new Exception("path");
                    foreach(int j in order){
                        await Bandwidth.Run(local,local,Bandwidth.TestMask(j),(i,txt)=>{results[i]=txt;Record(tests[i]+": "+txt);},timeout.Token);
                        if(results[j]==null||results[j]=="测试中…"||j>=4&&!results[j].Contains("12/12")||
                           j is 2 or 3&&!results[j].Contains("首轮丢包"))throw new Exception(tests[j]);
                        if(Bandwidth.SimulateLoss&&j==2&&(!results[j].Contains($"{.25:F2}%")||!results[j].Contains("重传 30 包")))
                            throw new Exception("loss accounting");
                        paths[j]=PathLabel(baseline,activePeer,j);
                    }
                    Bandwidth.SimulateLoss=false;
                    await Bandwidth.Run(local,local,1,(i,txt)=>Record("重复连接: "+txt),timeout.Token);
                    timeout.Cancel();
                    try{await listener;}catch(OperationCanceledException){}
                    RefreshPeers();
                }
                Height=810;
                await Capture("meter");
                using var doc=System.Text.Json.JsonDocument.Parse("""
                    {"tag_name":"v9.0.0","assets":[{"name":"LinkNat-Setup-9.0.0-x64.exe","size":3,
                    "browser_download_url":"https://github.com/HLity/LinkNat/releases/download/v9.0.0/LinkNat-Setup-9.0.0-x64.exe",
                    "digest":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"}]}
                    """);
                available=Release.Parse(doc.RootElement,CurrentVersion);
                if(File.Exists(available.FileName))throw new Exception("existing test asset");
                ShowPage(6);await Capture("update");
                if(File.Exists(available.FileName))throw new Exception("unexpected download");
                using var http=new System.Net.Http.HttpClient(new MockAsset());
                try{
                    await available.Download(http,_=>{},default);
                    if(!await available.Verified(available.FileName,default))throw new Exception("digest");
                    ready=true;status="9.0.0 已校验";ShowPage(6);await Capture("install");
                    File.WriteAllText(available.FileName,"bad");
                    if(await available.Verified(available.FileName,default))throw new Exception("invalid accepted");
                    await InstallNow();
                    if(ready||Installer!=null||!IsLoaded)throw new Exception("invalid installer accepted");
                }finally{File.Delete(available.FileName);}
                Record("offline OK");return;
            }
            await Capture("start");
            if(Tunnel.Adapter()!=null)throw new Exception("Existing adapter");
            foreach(string proto in new[]{"TCP","UDP","UDP+TCP"}){
                var p=new Profile{Name="LinkNat Test",Gateway=!App.Lite,Port=38267,Protocol=proto,Endpoint="localhost:38267"};
                p.SetPassword(Guid.NewGuid().ToString());
                store.Profiles.Clear();store.Profiles.Add(p);
                if(!App.Lite)await tunnel.Start(p);
                var info=new ProcessStartInfo(Path.Combine(Store.Tools,"easytier-core.exe")){
                    WorkingDirectory=Store.Tools,CreateNoWindow=true,UseShellExecute=false,
                    Arguments="--no-tun --disable-ipv6 --bind-device false --private-mode --disable-p2p --network-name LinkNat-1 --hostname TestPeer --stun-servers "+
                        (App.Lite?"-i 10.78.0.1/24 -l ":"--no-listener --dhcp 10.78.0.0/24 -p ")+(p.Dual?"tcp":proto.ToLowerInvariant())+"://127.0.0.1:38267"
                };
                info.Environment["ET_NETWORK_SECRET"]=p.Secret();
                using var peer=Process.Start(info);
                try{
                    if(App.Lite)await tunnel.Start(p);
                    Record(proto+" adapter "+Tunnel.Adapter()?.Name);
                    for(int i=0;i<14;i++){
                        await Task.Delay(1000);
                        (p.Id,p.Peers)=await tunnel.Read();
                        if(p.Id>0&&p.Peers.Any()&&(App.Lite||(p.Dual?tunnel.Tcp!=""&&tunnel.Udp!="":tunnel.Endpoint!="")))break;
                    }
                    Record($"{proto}: local {p.Address} remote {string.Join(",",p.Peers)} tcp={tunnel.Tcp!=""} udp={tunnel.Udp!=""}");
                    ShowPage(0);await Capture(proto);
                }finally{if(!peer.HasExited)peer.Kill(true);tunnel.Stop();}
                await Task.Delay(800);
                Record("clean="+(Tunnel.Adapter()==null));
            }
        }catch(Exception ex){Record(ex.ToString());}
        finally{tunnel.Stop();Record("end");Close();}
    }
    sealed class MockAsset : System.Net.Http.HttpMessageHandler {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,System.Threading.CancellationToken ct)
            =>Task.FromResult(new System.Net.Http.HttpResponseMessage{RequestMessage=request,Content=new System.Net.Http.StringContent("abc")});
    }
}
#endif
