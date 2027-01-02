using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace LinkNat;

internal record Release(string Version,string Url,long Size,string Hash){
    public string FileName=>Path.Combine(Store.Data,$"LinkNat-Setup-{Version}-x64.exe");
    internal static Release Parse(JsonElement root,Version current){
        var tag=root.GetProperty("tag_name").GetString();
        var text=tag?.TrimStart('v');
        if(!System.Version.TryParse(text,out var next)||next.ToString()!=text||tag!="v"+text&&tag!=text)
            throw new IOException("版本号无法识别");
        if(next<=current)return null;
        var name=$"LinkNat-Setup-{text}-x64.exe";
        var url=$"https://github.com/HLity/LinkNat/releases/download/{tag}/{name}";
        foreach(var asset in root.GetProperty("assets").EnumerateArray()){
            if(asset.GetProperty("name").GetString()!=name||asset.GetProperty("browser_download_url").GetString()!=url)continue;
            var size=asset.GetProperty("size").GetInt64();
            var hash=asset.TryGetProperty("digest",out var digest)?digest.GetString():null;
            if(size is >0 and <=268435456 && hash is {Length:71} && hash.StartsWith("sha256:",StringComparison.Ordinal)
                && Array.TrueForAll(hash[7..].ToCharArray(),Uri.IsHexDigit))return new(text,url,size,hash[7..]);
        }
        throw new IOException("未找到可校验的 Windows 安装包");
    }
    public async Task<bool> Verified(string path,CancellationToken ct){
        if(!File.Exists(path))return false;
        using var file=File.OpenRead(path);
        return file.Length==Size&&Convert.ToHexString(await SHA256.HashDataAsync(file,ct)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
    }
    public async Task Download(HttpClient http,Action<int> progress,CancellationToken ct){
        var temp=FileName+".part";
        try{
            using var response=await http.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,ct);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new IOException("下载地址不安全");
            using var input=await response.Content.ReadAsStreamAsync(ct);
            using(var output=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None,65536,true)){
                var buffer=new byte[65536];
                int n,percent=-1;
                while((n=await input.ReadAsync(buffer,ct))>0){
                    if(output.Position+n>Size)throw new IOException("安装包大小异常");
                    await output.WriteAsync(buffer.AsMemory(0,n),ct);
                    var value=(int)(output.Position*100/Size);
                    if(percent!=value)progress(percent=value);
                }
            }
            if(!await Verified(temp,ct))throw new IOException("安装包校验失败");
            ct.ThrowIfCancellationRequested();
            File.Move(temp,FileName,true);
        }finally{File.Delete(temp);}
    }
}

public partial class Shell {
    static readonly Version CurrentVersion=new(typeof(App).Assembly.GetName().Version.ToString(3));
    internal string Installer {get;private set;}
    string requestedInstaller;
    Release available;
    CancellationTokenSource updating;
    bool ready;
    TextBlock updateStatus;
    string status="";
    void UpdateControls(){
        var check=Btn("检查更新",()=>_=CheckRelease());
        var controls=Horizontal();
        updateStatus=T(status,13,"Muted");updateStatus.MaxWidth=220;updateStatus.TextWrapping=TextWrapping.Wrap;
        updateStatus.Margin=new Thickness(0,0,10,0);
        controls.Children.Add(updateStatus);
        if(updating!=null)controls.Children.Add(Btn("取消",()=>updating?.Cancel()));
        else{
            controls.Children.Add(check);
            if(available!=null){
                var action=ready?Btn("立即安装",()=>_=InstallNow(),true):Btn("下载更新",()=>_=DownloadRelease(),true);
                action.Margin=new Thickness(8,0,0,0);
                controls.Children.Add(action);
            }
        }
        SettingRow("\uE895","应用更新",controls);
        if(ready)Body.Children.Add(T("安装时将停止网络并退出 LinkNat。",13,"Muted"));
    }
    void RenderUpdate(){if(IsLoaded&&page==6)ShowPage(6);}
    async Task UpdateTask(string label,int seconds,Func<HttpClient,CancellationToken,Task> task){
        if(updating!=null)return;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        updating=cancel;status=label;RenderUpdate();
        try{
            using var http=new HttpClient{Timeout=Timeout.InfiniteTimeSpan};
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LinkNat/"+CurrentVersion);
            await task(http,cancel.Token);
        }catch(OperationCanceledException){status="已取消或超时";}
        catch(Exception e){status=e is IOException?e.Message:"请求失败，请重试";Log(e.Message);}
        finally{updating=null;RenderUpdate();}
    }
    Task CheckRelease()=>UpdateTask("正在检查…",15,async (http,ct)=>{
        using var doc=JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/HLity/LinkNat/releases/latest",ct));
        var release=Release.Parse(doc.RootElement,CurrentVersion);
        var cached=release!=null&&await release.Verified(release.FileName,ct);
        available=release;ready=cached;
        status=release==null?"已是最新版本":cached?release.Version+" 已下载":$"{release.Version} · {release.Size/1048576d:F1} MB";
    });
    Task DownloadRelease()=>UpdateTask("正在下载…",900,async (http,ct)=>{
        await available.Download(http,n=>updateStatus.Text=status=$"下载中 {n}%",ct);
        ready=true;status=available.Version+" 已校验";
    });
    async Task InstallNow(){
        if(busy||updating!=null||!ready||pending!=null)return;
        var release=available;
        try{
            if(!await release.Verified(release.FileName,CancellationToken.None)){
                ready=false;status="请重新下载";RenderUpdate();return;
            }
            if(!IsLoaded||busy||updating!=null||available!=release||pending!=null)return;
            requestedInstaller=release.FileName;
            confirmedExit=true;
            Close();
        }catch(Exception ex){Error(ex);}
        finally{confirmedExit=false;requestedInstaller=null;}
    }
}
