using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LinkNat;

internal class Session {
    long sampled;
    readonly Dictionary<string,(long Up,long Down)> previous=new();
    public Dictionary<string,Usage> Totals {get;}=new();
    public static string Key(Peer peer,string room)=>room==""?$"local:{peer.Name}:{peer.Id}":$"room:{room}:{peer.Id}";
    public void Sample(Profile profile,string room){
        var stamp=Environment.TickCount64;
        double seconds=(stamp-sampled)/1000d;
        sampled=stamp;
        foreach(var peer in profile.Peers){
            var key=Key(peer,room);
            if(!Totals.TryGetValue(key,out var now))Totals[key]=now=new();
            if(!profile.Traffic.TryGetValue(key,out var all))profile.Traffic[key]=all=new();
            all.Name=peer.Name;all.Address=peer.Address;
            foreach(var (id,counts) in peer.Links){
                bool known=previous.TryGetValue(id,out var last);
                previous[id]=counts;
                static long Delta(long n,long old)=>n>=old?n-old:n;
                var up=Delta(counts.Up,last.Up);
                var down=Delta(counts.Down,last.Down);
                if(known&&seconds>0&&peer.Channels.TryGetValue(id,out var channel)){
                    channel.Up=up/seconds;channel.Down=down/seconds;
                }
                all.Measured=now.Measured=true;
                now.Up+=up;all.Up+=up;
                now.Down+=down;all.Down+=down;
            }
        }
    }
}

public partial class Shell {
    Session session=new();
    DateTime saved;
    StackPanel past;
    string online;
    string MemberKey(Peer m)=>Session.Key(m,tunnel.RoomId);
    static string SizeText(long count){
        double value=count;
        var units=new[]{"B","KB","MB","GB","TB","PB"};
        int i=0;
        while(value>=1024&&i<units.Length-1){value/=1024;i++;}
        return $"{value:0.##} {units[i]}";
    }
    TextBlock UsageLine(Usage usage,bool cumulative){
        string Count(long? n)=>usage?.Measured==true?SizeText(n.Value):"—";
        var text=T($"{(cumulative?"累计":"本次")}上传 {Count(usage?.Up)}      下载 {Count(usage?.Down)}",12,"Muted");
        text.ToolTip="按本机直连隧道统计，含协议开销和转发流量。仅经中转时无法单独计量。";
        text.Margin=new Thickness(0,0,0,6);
        return text;
    }
    void RefreshPast(){
        past.Children.Clear();
        var active=P.Peers.Select(MemberKey).ToHashSet();
        foreach(var (key,m) in P.Traffic.OrderByDescending(x=>active.Contains(x.Key)).ThenBy(x=>x.Value.Name)){
            bool here=active.Contains(key);
            var row=new StackPanel{Margin=new Thickness(0,4,0,4)};
            row.Children.Add(Columns(new double[]{1,0,0},T(m.Name,14,"Ink",true),
                Horizontal(T(m.Address,13),IconButton("\uE8C8","复制虚拟地址",()=>Copy(m.Address))),
                T(here?"在线":"离线",13,here?"Good":"Muted")));
            row.Children.Add(UsageLine(m,true));
            past.Children.Add(row);
        }
        if(P.Traffic.Count==0)past.Children.Add(T("暂无成员记录",13,"Muted"));
    }
}
