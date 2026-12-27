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
}
#endif
