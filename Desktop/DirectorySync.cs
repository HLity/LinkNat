using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LinkNat;

sealed class DirectorySync {
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(9),MaxResponseContentBufferSize=2048
    };
    readonly Uri uri;
    readonly string room,owner;
    readonly byte[] encryption,master;
    readonly string gateway;
    static byte[] Bytes(string s)=>Encoding.UTF8.GetBytes(s);
    static byte[] Unlock(byte[] bytes)=>ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
    public static string Host(string input){
        var host=input.Trim().ToLowerInvariant();
        if(host.StartsWith("https://"))host=host[8..];
        host=host.TrimEnd('/');
        if(host.Length>253||!host.Contains('.')||Uri.CheckHostName(host)!=UriHostNameType.Dns||
           !System.Text.RegularExpressions.Regex.IsMatch(host,@"^[a-z0-9.-]+$"))
            throw new Exception("请输入同步服务器域名，不要包含路径或端口。");
        return host;
    }
    static string Publisher(string host)=>Path.Combine(Store.Data,"publisher-"+Host(host)+".bin");
    public static void Configure(Profile p,Profile old,string host,string password){
        p.Server=Host(host);
        if(p.Gateway&&!File.Exists(Publisher(p.Server)))throw new Exception("本机未配置该域名的发布权限。");
        string pub=p.Gateway?Tunnel.Public(p):p.Peers[0].Key;
        if(password==""&&old?.Server==p.Server&&old.PasswordKey!=""&&(p.Gateway||old.Peers[0].Key==pub)){
            p.PasswordKey=old.PasswordKey;return;
        }
        if(password.Length==0)throw new Exception("请输入网络密码。");
        var key=Rfc2898DeriveBytes.Pbkdf2(password,Bytes("LinkNat/v1/"+p.Server+"/"+pub),600000,HashAlgorithmName.SHA256,32);
        p.PasswordKey=Convert.ToBase64String(ProtectedData.Protect(key,null,DataProtectionScope.CurrentUser));
        CryptographicOperations.ZeroMemory(key);
    }
    byte[] Derive(string purpose)=>HMACSHA256.HashData(master,Bytes(purpose));
    public string SharedKey(string client)=>Convert.ToBase64String(Derive("peer/"+client));
    public DirectorySync(Profile profile){
        var host=Host(profile.Server);
        uri=new Uri("https://"+host+"/v1/endpoint");
        gateway=profile.Gateway?Tunnel.Public(profile):profile.Peers[0].Key;
        master=Unlock(Convert.FromBase64String(profile.PasswordKey));
        if(profile.Gateway)owner=Convert.ToBase64String(Unlock(File.ReadAllBytes(Publisher(host))));
        room=Convert.ToHexString(Derive("room/"+gateway)).ToLowerInvariant();
        encryption=Derive("endpoint/"+gateway);
    }
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    byte[] Seal(string endpoint){
        if(!Profile.ValidEndpoint(endpoint))throw new Exception("公网映射无效。");
        var data=Bytes(Now+" "+endpoint);
        var box=new byte[28+data.Length];
        RandomNumberGenerator.Fill(box.AsSpan(0,12));
        using var aes=new AesGcm(encryption,16);
        aes.Encrypt(box.AsSpan(0,12),data,box.AsSpan(28),box.AsSpan(12,16),Bytes(room));
        return box;
    }
    string Open(byte[] box){
        if(box.Length is <36 or >128)throw new Exception("同步数据格式错误。");
        var data=new byte[box.Length-28];
        using var aes=new AesGcm(encryption,16);
        aes.Decrypt(box.AsSpan(0,12),box.AsSpan(28),box.AsSpan(12,16),data,Bytes(room));
        var parts=Encoding.UTF8.GetString(data).Split(' ');
        if(parts.Length!=2||!long.TryParse(parts[0],out var stamp)||stamp<Now-100||stamp>Now+60||!Profile.ValidEndpoint(parts[1]))
            throw new Exception("同步地址无效或已过期，请检查系统时间。");
        return parts[1];
    }
    public async Task<string> Exchange(string endpoint,CancellationToken cancel){
        using var request=new HttpRequestMessage(HttpMethod.Post,uri);
        string json;
        if(owner!=null){
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",owner);
            json=JsonSerializer.Serialize(new{room,data=Seal(endpoint)});
        }else json=JsonSerializer.Serialize(new{room});
        request.Content=new StringContent(json,Encoding.UTF8,"application/json");
        using var response=await http.SendAsync(request,cancel);
        if(response.StatusCode==HttpStatusCode.NotFound)throw new Exception("未找到映射，请确认网关已启动、域名、公钥和密码正确。");
        if(response.StatusCode==HttpStatusCode.Forbidden)throw new Exception("服务器拒绝发布，请检查发布权限。");
        if(owner!=null&&response.StatusCode==HttpStatusCode.NoContent)return endpoint;
        if(owner==null&&response.StatusCode==HttpStatusCode.OK)return Open(await response.Content.ReadAsByteArrayAsync(cancel));
        throw new Exception("地址同步失败，HTTP "+(int)response.StatusCode);
    }
}
