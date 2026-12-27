using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace LinkNat;

public enum Access { Full, GatewayOnly, Selected, Disabled }
public record Peer(string Name, int Id, string Key,Access Policy=Access.Full,string TargetKey=null);
public class Profile {
    public string Name {get;set;} = "我的网络";
    public int Id {get;set;} = 1;
    public string Endpoint {get;set;} = "";
    public string Server {get;set;} = "";
    public string PasswordKey {get;set;} = "";
    public bool Sync=>!string.IsNullOrEmpty(Server);
    public List<Peer> Peers {get;set;} = new();
    public bool Legacy {get;set;}
    public bool Gateway => Id==1;
    public string Address => $"10.77.0.{Id}";
    public override string ToString()=>Name;
    public static bool ValidKey(string text) {
        try {return text.Length==44 && Convert.FromBase64String(text).Length==32 &&
            Convert.ToBase64String(Convert.FromBase64String(text))==text;} catch {return false;}
    }
    public static bool ValidEndpoint(string text) =>
        IPEndPoint.TryParse(text,out var ep) && ep.AddressFamily==AddressFamily.InterNetwork &&
        ep.Port>0 && text==ep.ToString() && !IPAddress.IsLoopback(ep.Address) &&
        ep.Address.GetAddressBytes()[0] is >0 and <224;
    public void Validate() {
        if(Peers.Any(m=>!Enum.IsDefined(m.Policy)||m.Policy==Access.Selected&&
            !Peers.Any(t=>t.Key==m.TargetKey&&t.Key!=m.Key&&t.Policy!=Access.Disabled)))
            throw new Exception("请为受限成员重新选择有效的访问目标。");
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>30||Id<1||Id>254) throw new Exception("请填写网络名称和有效的本机地址。");
        if(Sync&&(DirectorySync.Host(Server)!=Server||string.IsNullOrEmpty(PasswordKey)))throw new Exception("同步配置不完整。");
        if(!Gateway && ((!Sync&&!ValidEndpoint(Endpoint))||Peers.Count!=1||Peers[0].Id!=1))
            throw new Exception("请填写网关的 IPv4:端口 和公钥。");
        if(Peers.Any(p=>p.Id==Id||p.Id<1||p.Id>254||!ValidKey(p.Key)) ||
            Peers.DistinctBy(p=>p.Id).Count()!=Peers.Count || Peers.DistinctBy(p=>p.Key).Count()!=Peers.Count)
            throw new Exception("成员地址或公钥无效、重复。");
    }
}
public class Store {
    public int Index {get;set;}
    public List<Profile> Profiles {get;set;} = new();
    public bool Tray {get;set;} = true;
    public bool Probe {get;set;} = true;
    public bool PrintScreen {get;set;} = true;
    public string Accent {get;set;} = "#0067C0";
    public string ThemeMode {get;set;} = "系统";
    public string CloseMode {get;set;} = "询问";
    public bool Collapsed {get;set;}
    public double[] Bounds {get;set;}
    public bool Maximized {get;set;}
    public static readonly string Root=AppContext.BaseDirectory;
    public static readonly string Data=Path.Combine(Root,"Data");
    public const string LegacyTools=@"D:\Program Files\PalWG";
    public static readonly string Tools=Path.Combine(Root,"Tools");
    public static readonly string FileName=Path.Combine(Data,"networks.json");
    public Profile Current()=>Profiles[Index];
    public static Store Load(){
        Directory.CreateDirectory(Data);
        var info=new DirectoryInfo(Data);
        if(info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new Exception("配置目录不能为链接。");
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        foreach(var id in new[]{WellKnownSidType.BuiltinAdministratorsSid,WellKnownSidType.LocalSystemSid})
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id,null),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        info.SetAccessControl(acl);
        if(File.Exists(FileName)) {
            var saved=JsonSerializer.Deserialize<Store>(File.ReadAllText(FileName));
            foreach(var p in saved.Profiles) p.Validate();
            if(saved.Profiles.Count>0 && saved.Index>=0 && saved.Index<saved.Profiles.Count) return saved;
            throw new Exception("配置文件无效，没有覆盖原文件。");
        }
        var s=new Store();
        var profile=new Profile();
        var legacy=Path.Combine(LegacyTools,"PalA.conf");
        if(File.Exists(legacy)&&File.Exists(Path.Combine(LegacyTools,"A.key"))){
            string key=null;
            foreach(var line in File.ReadLines(legacy)){
                if(line.StartsWith("PublicKey = ")) key=line[12..].Trim();
                if(line.StartsWith("AllowedIPs = 10.77.0.") && Profile.ValidKey(key??"") &&
                    int.TryParse(line.Split('.')[3].Split('/')[0],out var n))
                    profile.Peers.Add(new Peer("成员 "+n,n,key));
            }
            profile.Legacy=true;
            profile.Name="PalWG";
        }
        profile.Validate();
        s.Profiles.Add(profile);
        s.Save();
        return s;
    }
    public void Save(){
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));
        File.Move(FileName+".tmp",FileName,true);
    }
}

class Tunnel {
    const string Name="LinkNat01";
    static string Conf=>Path.Combine(Store.Data,Name+".conf");
    Process relay;
    bool owned;
    public volatile string Endpoint="";
    public volatile bool Running;
    public bool RelayDead=>relay!=null&&relay.HasExited;
    public static NetworkInterface Adapter()=>NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(i=>i.Name==Name);
    public static bool Installed(){
        using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WireGuardTunnel$"+Name);
        return key!=null;
    }
    static string Tool(bool service){
        var path=Path.Combine(Store.Tools,service?"wireguard.exe":"wg.exe");
        if(!File.Exists(path)) throw new Exception("未找到 WireGuard 组件，请重新安装 LinkNat。");
        var expected=service?"04C71FB1A555A6ACE40D3AE9113C90C4829D7CA1D6C903FD20A8D41A0E2BEF94":"E1F8CB5C9E30A878FA7EB0B2251BB4EB4946E669063E6FD5E4383CA4BD0DCAF2";
        if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))!=expected) throw new Exception("WireGuard 组件版本不匹配，已取消操作。");
        return path;
    }
    static string Run(string exe,string args,string input=null){
        using var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=input!=null,RedirectStandardOutput=true,RedirectStandardError=true});
        if(input!=null){p.StandardInput.WriteLine(input);p.StandardInput.Close();}
        var output=p.StandardOutput.ReadToEndAsync();
        var errors=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(20000)){p.Kill();throw new Exception("WireGuard 操作超时。");}
        if(p.ExitCode!=0) throw new Exception("操作失败："+Path.GetFileName(exe)+" ("+p.ExitCode+")");
        return output.GetAwaiter().GetResult().Trim();
    }
    static string Secret(Profile p){
        var path=p.Legacy?Path.Combine(Store.LegacyTools,"A.key"):Path.Combine(Store.Data,"device.key");
        if(!File.Exists(path)&&!p.Legacy) {
            var k=Run(Tool(false),"genkey");
            if(!Profile.ValidKey(k))throw new Exception("生成密钥失败。");
            File.WriteAllText(path,k,Encoding.ASCII);
        }
        var secret=File.ReadAllText(path).Trim();
        if(!Profile.ValidKey(secret))throw new Exception("本机密钥无效。");
        return secret;
    }
    public static string Public(Profile p)=>Run(Tool(false),"pubkey",Secret(p));
    public static Dictionary<string,long> Handshakes() => Run(Tool(false),"show "+Name+" latest-handshakes")
        .Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim().Split('\t'))
        .Where(x=>x.Length==2).ToDictionary(x=>x[0],x=>long.Parse(x[1]));
    readonly object lifecycle=new();
    public void UpdateEndpoint(Profile p,string endpoint, System.Threading.CancellationToken token){
        lock(lifecycle){
            if(token.IsCancellationRequested||!Running||p.Gateway||!Profile.ValidEndpoint(endpoint))return;
            Run(Tool(false),$"set {Name} peer {p.Peers[0].Key} endpoint {endpoint}");
            Endpoint=endpoint;
        }
    }
    public void Start(Profile p,DirectorySync sync,string endpoint){
        p.Validate();
        if(!p.Gateway&&!Profile.ValidEndpoint(endpoint))throw new Exception("网关地址无效。");
        var enabled=p.Peers.Where(m=>m.Policy!=Access.Disabled).ToArray();
        if(enabled.Length==0)throw new Exception("请先允许至少一位成员接入。");
        if(Installed()||Adapter()!=null)throw new Exception("已存在 LinkNat01 隧道，请先停止它。");
        if(NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString().StartsWith("10.77.0."))))
            throw new Exception("10.77.0.0/24 已被其他适配器使用，请先检查旧隧道。");
        if(p.Gateway && IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e=>e.Port is 51820 or 51821))
            throw new Exception("UDP 51820 或 51821 已被占用。");
        var ownKey=Public(p);
        if(p.Peers.Any(x=>x.Key==ownKey))throw new Exception("不能将本机公钥用作对端公钥。");
        var config=new StringBuilder("[Interface]\r\nAddress = "+p.Address+(p.Gateway?"/24\r\nListenPort = 51820":"/32")+"\r\nMTU = 1280\r\nPrivateKey = "+Secret(p)+"\r\n");
        foreach(var peer in enabled){
            config.Append("\r\n[Peer]\r\nPublicKey = "+peer.Key+"\r\nAllowedIPs = ");
            config.Append(p.Gateway?$"10.77.0.{peer.Id}/32\r\n":$"10.77.0.0/24\r\nEndpoint = {endpoint}\r\nPersistentKeepalive = 25\r\n");
            if(sync!=null)config.Append("PresharedKey = "+sync.SharedKey(p.Gateway?peer.Key:ownKey)+"\r\n");
        }
        File.WriteAllText(Conf,config.ToString(),Encoding.ASCII);
        try {
            if(p.Gateway)AccessRules.Apply(enabled);
            Run(Tool(true),"/installtunnelservice \""+Conf+"\"");
            owned=true;
            for(int n=0; n<40; n++){
                if(Adapter()?.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()==p.Address)==true)break;
                if(n==39)throw new Exception("隧道地址未就绪。");
                System.Threading.Thread.Sleep(250);
            }
            if(p.Gateway){
                if(enabled.Length>1)Run(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -Command \"Set-NetIPInterface -InterfaceAlias LinkNat01 -AddressFamily IPv4 -Forwarding Enabled -PolicyStore ActiveStore -ErrorAction Stop\"");
                relay=new Process {StartInfo=new ProcessStartInfo(Path.Combine(Store.Root,"LinkNat-Relay.exe")){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
                relay.OutputDataReceived+=(s,e)=>{
                    if(e.Data?.StartsWith("Endpoint = ")==true)Endpoint=e.Data[11..].Trim();
                    else if(e.Data=="STUN unavailable")Endpoint="";
                };
                relay.Start();relay.BeginOutputReadLine();relay.BeginErrorReadLine();
            }else Endpoint=endpoint;
            Running=true;
        } catch {Stop();throw;}
    }
    public void Stop(){lock(lifecycle)StopCore();}
    void StopCore(){
        Running=false;
        if(relay!=null){
            if(!relay.HasExited){relay.Kill();relay.WaitForExit(3000);}
            relay.Dispose();relay=null;
        }
        Endpoint="";
        if(owned&&Installed())Run(Tool(true),"/uninstalltunnelservice "+Name);
        owned=false;
        if(!Installed()){
            AccessRules.Clear();
            if(File.Exists(Conf))File.Delete(Conf);
        }
    }
    public void Recover(){
        if(!File.Exists(Conf))throw new Exception("隧道不属于本次安装，请手动检查。");
        owned=true;
        Stop();
    }
}
