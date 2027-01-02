using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace LinkNat;

// A Wintun adapter belongs to the creating handle. Never remove the shared driver.
sealed class AdapterLease : IDisposable {
    [UnmanagedFunctionPointer(CallingConvention.Winapi,CharSet=CharSet.Unicode,SetLastError=true)]
    delegate IntPtr Create(string name,string type,IntPtr guid);
    delegate void Release(IntPtr handle);
    IntPtr library,handle;
    Release release;
    public bool Installed=>handle!=IntPtr.Zero;
    public void Install(){
        if(Installed||Tunnel.Adapter()!=null)throw new IOException("网卡已存在，请先停止占用它的网络。");
        library=NativeLibrary.Load(Path.Combine(Store.Tools,"wintun.dll"));
        try{
            release=Marshal.GetDelegateForFunctionPointer<Release>(NativeLibrary.GetExport(library,"WintunCloseAdapter"));
            var create=Marshal.GetDelegateForFunctionPointer<Create>(NativeLibrary.GetExport(library,"WintunCreateAdapter"));
            handle=create(Tunnel.Device,"LinkNat",IntPtr.Zero);
            if(!Installed)throw new Win32Exception(Marshal.GetLastWin32Error());
        }catch{Dispose();throw;}
    }
    public void Dispose(){
        if(Installed){release(handle);handle=IntPtr.Zero;}
        if(library!=IntPtr.Zero){NativeLibrary.Free(library);library=IntPtr.Zero;}
    }
}

public partial class Shell {
    readonly AdapterLease adapter=new();
    void AdapterControls(){
        var present=Tunnel.Adapter()!=null;
        var install=Btn("安装网卡",()=>_=ChangeAdapter(true));
        var remove=Btn("卸载网卡",()=>_=ChangeAdapter(false));
        install.IsEnabled=Editable()&&!present&&!adapter.Installed;
        remove.IsEnabled=Editable()&&adapter.Installed;
        install.Margin=new Thickness(12,0,8,0);
        var state=busy?"处理中":adapter.Installed?"已安装（临时）":present?Tunnel.Device:"未安装";
        SettingRow("\uE968","虚拟网卡",Horizontal(T(state,13,"Muted"),install,remove));
        var note=T("停止网络后可手动安装测试。启动网络或退出时释放临时网卡，不卸载共享驱动。",12,"Muted");
        note.Margin=new Thickness(0,6,0,8);note.TextWrapping=TextWrapping.Wrap;Body.Children.Add(note);
    }
    async Task ChangeAdapter(bool install){
        if(!Editable())return;
        busy=true;
        try{
            ShowPage(3);
            if(install)await Task.Run(adapter.Install);
            else await Task.Run(adapter.Dispose);
            Notify(install?"虚拟网卡已安装":"虚拟网卡已卸载");
        }catch(Exception e){Error(e);}
        finally{busy=false;ShowPage(page);}
    }
}
