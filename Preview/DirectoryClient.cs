using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LinkNat;

record Room(string Key,int Id,string[] Peers,bool Relay,string RoomId=null);
static class DirectoryClient {
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=65536
    };
    public static async Task<Room> Sync(Profile p,string tcp,string udp,CancellationToken ct){
        var data=new {node=p.Node,code=p.Secret(),tcp,udp,roomId=p.PreferenceRoom,
            preferences=p.Dual?p.Preferences:null};
        using var response=await http.PostAsJsonAsync("https://"+p.Server+"/v2/sync",data,ct);
        if(!response.IsSuccessStatusCode)throw new IOException(response.StatusCode switch{
            HttpStatusCode.Forbidden=>"邀请码不正确或管理员尚未启用网络。",
            HttpStatusCode.TooManyRequests=>"尝试次数过多，请一分钟后重试。",
            HttpStatusCode.Conflict=>"网络地址已分配完毕。",
            _=>"地址同步失败，HTTP "+(int)response.StatusCode
        });
        var room=await response.Content.ReadFromJsonAsync<Room>(ct);
        if(room?.Key?.Length!=64||room.Id is <1 or >254||room.Peers==null||room.Peers.Length>510)
            throw new IOException("服务器返回的网络配置无效。");
        return room with {Peers=room.Peers.Where(ValidPeer).ToArray()};
    }
    static bool ValidPeer(string url){
        if(url==null||!(url.StartsWith("tcp://")||url.StartsWith("udp://")))return false;
        var parts=url[6..].Split(':');
        return parts.Length==2&&IPAddress.TryParse(parts[0],out var ip)&&ip.ToString()==parts[0]&&
            UdpBridge.PublicIPv4(ip)&&ushort.TryParse(parts[1],out var port)&&port>0&&port.ToString()==parts[1];
    }
}
