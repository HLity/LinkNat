using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace LinkNat;

public partial class Shell {
    string expanded,meterStatus="";
    CancellationTokenSource meter;
    static readonly string[] tests={"TCP 上传","TCP 下载","UDP 上传","UDP 下载","TCP 延迟","UDP 延迟"};
    static readonly int[] order={4,5,0,1,2,3};
    string[] results=new string[tests.Length],paths=new string[tests.Length];
    void ResetMeter(){
        meter?.Cancel();meter=null;expanded=null;meterStatus="";Array.Clear(results);Array.Clear(paths);
    }
    void Expand(Peer peer){
        if(meter!=null){Notify("请先停止当前测速");return;}
        var key=MemberKey(peer);
        bool collapse=expanded==key;
        ResetMeter();
        if(!collapse)expanded=key;
        RefreshPeers();
    }
    void ShowMeter(Peer peer){
        var panel=new StackPanel{Margin=new Thickness(14,0,14,10)};
        panel.Children.Add(Line());
        var links=peer.Channels.Values.OrderBy(c=>c.Protocol).ToArray();
        var main=links.OrderByDescending(c=>c.Up+c.Down).FirstOrDefault();
        double total=links.Sum(c=>Math.Max(0,c.Up+c.Down));
        bool dominant=total>=1024&&main.Up+main.Down>total*.6;
        panel.Children.Add(Columns(new double[]{1,0},T("实时隧道",14,"Ink",true),
            T(links.Length==0?"中转无独立数据":dominant?"主要流量 · "+main.Protocol:total<1024?"暂无明显流量":"多通道活跃",12,"Link")));
        var widths=new double[]{1,1,1,1};
        var head=Columns(widths,T("通道",12,"Muted"),T("延迟",12,"Muted"),T("上传速率",12,"Muted"),T("下载速率",12,"Muted"));
        head.Margin=new Thickness(8,10,8,3);panel.Children.Add(head);
        foreach(var c in links){
            bool hot=dominant&&c==main;
            string Rate(double v)=>v<0?"—":Speed(v);
            var grid=Columns(widths,T(c.Protocol,13,hot?"Link":"Ink",true),
                T(c.Micros>0&&store.Probe?$"{c.Micros/1000d:0.#} ms":"—",13),T(Rate(c.Up),13),T(Rate(c.Down),13));
            panel.Children.Add(new Border{Child=grid,Padding=new Thickness(8,6,8,6),Background=hot?B("Tint"):Clear,CornerRadius=new CornerRadius(4)});
        }
        panel.Children.Add(Line());
        bool running=meter!=null;
        var run=Btn(running?"停止":"全部测试",()=>{if(meter!=null)meter.Cancel();else _=Measure(peer,63);},!running);
        var probe=Btn("仅测延迟",()=>_=Measure(peer,48));
        probe.IsEnabled=!running;probe.Margin=new Thickness(0,0,6,0);
        panel.Children.Add(Columns(new double[]{1,0,0},T("虚拟局域网测速",14,"Ink",true),probe,run));
        if(tunnel.SpeedError!="")panel.Children.Add(T(tunnel.SpeedError,12,"Warn"));
        var note=T("延迟各测 12 次 · 每项 10 MB · UDP 为调速后的有效速度 · 隧道按流量估算",12,"Muted");
        note.Margin=new Thickness(0,5,0,7);note.TextWrapping=TextWrapping.Wrap;panel.Children.Add(note);
        foreach(int i in order){
            if(i==0)panel.Children.Add(Line());
            int mask=1<<i;
            var single=IconButton("\uE768","测试 "+tests[i],()=>_=Measure(peer,mask));
            single.IsEnabled=!running;
            var result=T(results[i]??"—",13,"Muted");result.TextWrapping=TextWrapping.Wrap;
            var detail=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,4,6,4)};
            detail.Children.Add(result);
            if(paths[i]!=null)detail.Children.Add(T(paths[i],12,"Link"));
            panel.Children.Add(Columns(new double[]{.25,1,0},T(tests[i],13),detail,single));
        }
        if(meterStatus!=""){
            var status=T(meterStatus,13,"Link");status.TextWrapping=TextWrapping.Wrap;panel.Children.Add(status);
        }
        rows.Children.Add(panel);
    }
    async Task<Peer> Snapshot(Peer peer){
        try{return (await tunnel.Read()).Item2.FirstOrDefault(p=>p.Address==peer.Address);}
        catch(Exception){return null;}
    }
    static string PathLabel(Peer before,Peer after,int index){
        const string unknown="隧道未确定";
        if(before==null||after==null)return unknown;
        if(before.Links.Count==0&&after.Links.Count==0)return after.Route=="经中转"?"经中转":unknown;
        if(before.Links.Count!=after.Links.Count)return "隧道发生切换";
        var bytes=new System.Collections.Generic.Dictionary<string,long>();
        foreach(var (id,a) in before.Links){
            if(!after.Links.TryGetValue(id,out var b)||b.Up<a.Up||b.Down<a.Down||
               !after.Channels.TryGetValue(id,out var channel))return "隧道发生切换";
            bytes.TryGetValue(channel.Protocol,out long previous);
            bytes[channel.Protocol]=previous+(index%2==0?b.Up-a.Up:b.Down-a.Down);
        }
        if(index>=4)return bytes.Count==1?"可用隧道 · "+bytes.Keys.First():"多通道 · 探针路径未确定";
        var total=bytes.Values.Sum();
        if(total<5000000)return unknown;
        var top=bytes.MaxBy(kv=>kv.Value);
        return top.Value>=total*.85?"主要隧道 · "+top.Key:"混合隧道 · "+string.Join(" + ",bytes.Where(k=>k.Value>0).Select(k=>k.Key));
    }
    async Task Measure(Peer peer,int mask){
        if(meter!=null||!Active||busy||P.Id==0||MemberKey(peer)!=expanded)return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        meter=cancel;
        meterStatus="正在连接对方…";
        var selected=order.Where(i=>(mask&(1<<i))!=0).ToArray();
        foreach(var i in selected){results[i]=null;paths[i]=null;}
        RefreshPeers();
        int failed=0;
        try{
            var local=IPAddress.Parse(P.Address);var remote=IPAddress.Parse(peer.Address);
            foreach(int i in selected){
                cancel.Token.ThrowIfCancellationRequested();
                meterStatus="正在测试 · "+tests[i];results[i]="测试中…";
                if(page==2)RefreshPeers();
                var before=await Snapshot(peer);
                cancel.Token.ThrowIfCancellationRequested();
                try{
                    string result=null;
                    await Bandwidth.Run(local,remote,Bandwidth.TestMask(i),(_,text)=>result=text,cancel.Token);
                    var after=await Snapshot(peer);
                    cancel.Token.ThrowIfCancellationRequested();
                    results[i]=result;paths[i]=PathLabel(before,after,i);
                    if(result.StartsWith("无应答"))failed++;
                }catch(Exception ex){
                    cancel.Token.ThrowIfCancellationRequested();
                    failed++;Log(ex.Message);results[i]=ex.Message;
                }
            }
            meterStatus=failed==0?"测速完成":$"测试结束 · {failed} 项未完成";
        }catch(OperationCanceledException){
            if(meter==cancel){
                meterStatus="测速已停止或超时";
                foreach(int i in selected)if(results[i]=="测试中…")results[i]="未完成";
            }
        }finally{
            if(meter==cancel){meter=null;if(page==2)RefreshPeers();}
        }
    }
}
