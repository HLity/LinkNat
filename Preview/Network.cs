using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinkNat;

public record Peer(string Name,int Id,string Address,string Route,long Delay){
    public Dictionary<string,(long Up,long Down)> Links {get;}=new();
    public Dictionary<string,ChannelStats> Channels {get;}=new();
}
public class ChannelStats {
    public string Protocol;
    public long Micros;
    public double Up=-1,Down=-1;
}
public class Usage {
    public string Name {get;set;}
    public string Address {get;set;}
    public long Up {get;set;}
    public long Down {get;set;}
    public bool Measured {get;set;}
}
public class Profile {
    public Dictionary<string,Usage> Traffic {get;set;}=new();
    public string Name {get;set;}="尚未加入网络";
    public bool Gateway {get;set;}
    public string Protocol {get;set;}="UDP+TCP";
    public Dictionary<int,string> Preferences {get;set;}=new();
    public string PreferenceRoom {get;set;}="";
    [JsonIgnore] public string ProtocolLabel=>Dual?"自动":Protocol;
    [JsonIgnore] public string Target=>Protocol=="UDP"?Udp:Endpoint;
    public string Endpoint {get;set;}="";
    public string UdpEndpoint {get;set;}="";
    public string Server {get;set;}="";
    public string Node {get;set;}=Guid.NewGuid().ToString("N");
    [JsonIgnore] public bool Hosted=>Server!="";
    [JsonIgnore] public bool Listen=>Gateway||Hosted;
    [JsonIgnore] public bool Dual=>Protocol=="UDP+TCP";
    [JsonIgnore] public string Udp=>UdpEndpoint==""?Endpoint:UdpEndpoint;
    public int Port {get;set;}=31880;
    public string Device {get;set;}=Environment.MachineName;
    public string Credential {get;set;}
    [JsonIgnore] public List<Peer> Peers {get;set;}=new();
    [JsonIgnore] public int Id {get;set;}
    [JsonIgnore] public string Address=>Id==0?"—":"10.78.0."+Id;
    public void SetPassword(string password){
        if(password.Length==0)throw new Exception("请填写网络密码。");
        var key=Hosted?Encoding.UTF8.GetBytes(password):Rfc2898DeriveBytes.Pbkdf2(password,Encoding.UTF8.GetBytes("LinkNat/Preview/1"),600000,HashAlgorithmName.SHA256,32);
        try{Credential=Convert.ToBase64String(ProtectedData.Protect(key,null,DataProtectionScope.CurrentUser));}
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    public string Secret(){
        var bytes=ProtectedData.Unprotect(Convert.FromBase64String(Credential),null,DataProtectionScope.CurrentUser);
        try{return Hosted?Encoding.UTF8.GetString(bytes):Convert.ToHexString(bytes);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    public void Validate(){
        if(string.IsNullOrWhiteSpace(Name)||string.IsNullOrWhiteSpace(Device))throw new Exception("请填写名称。");
        if(Protocol is not ("TCP" or "UDP" or "UDP+TCP")||Port<1024||Port>65535)throw new Exception("监听端口范围为 1024 至 65535。");
        if(Hosted){
            if(Uri.CheckHostName(Server)!=UriHostNameType.Dns)throw new Exception("请输入同步服务器域名。");
            return;
        }
        if(Gateway)return;
        ValidateAddress(Endpoint);
        if(UdpEndpoint!="")ValidateAddress(Udp);
    }
    public static void ValidateAddress(string value){
        var parts=value.Split(':');
        if(parts.Length!=2||Uri.CheckHostName(parts[0]) is not (UriHostNameType.Dns or UriHostNameType.IPv4)
            ||!ushort.TryParse(parts[1],out var port)||port==0||IPAddress.TryParse(parts[0],out var ip)&&IPAddress.IsLoopback(ip))
            throw new Exception("请输入 IPv4 或域名和端口，如 192.168.1.5:31880。");
    }
}
public class Store {
    public int Index {get;set;}
    public List<Profile> Profiles {get;set;}=new();
    public bool MinimizeToTray {get;set;}
    public bool Probe {get;set;}=true;
    public bool PrintScreen {get;set;}=true;
    public string Accent {get;set;}="#0067C0";
    public string ThemeMode {get;set;}="系统";
    public string CloseMode {get;set;}="询问";
    public bool Collapsed {get;set;}
    public double[] Bounds {get;set;}
    public bool Maximized {get;set;}
    public static readonly string Root=AppContext.BaseDirectory;
    public static readonly string Data=Path.Combine(Root,"Data");
#if DEBUG
    static Store(){
        if(Array.Exists(Environment.GetCommandLineArgs(),x=>x=="--offline-check"))
            Data=Path.Combine(Root,"OfflineCheck");
    }
#endif
    public static readonly string Tools=Path.Combine(Root,"Tools");
    static string FileName=>Path.Combine(Data,App.Lite?"networks.json":"networks-v2.json");
    readonly Profile empty=new();
    public Profile Current()=>Profiles.Count==0?empty:Profiles[Index];
    public static Store Load(){
        var info=Directory.CreateDirectory(Data);
        if(info.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new Exception("配置目录不能为链接。");
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        foreach(var id in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id,null),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        info.SetAccessControl(acl);
        if(!File.Exists(FileName))return new Store();
        var s=JsonSerializer.Deserialize<Store>(File.ReadAllText(FileName));
        foreach(var p in s.Profiles)p.Validate();
        if(s.Index<0||s.Index>=Math.Max(1,s.Profiles.Count))throw new Exception("配置文件损坏，原文件已保留。");
        return s;
    }
    public void Save(){
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));
        File.Move(FileName+".tmp",FileName,true);
    }
}
