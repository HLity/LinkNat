using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace LinkNat;

// Windows Filtering Platform (x64). Each restricted address belongs to a /32
// WireGuard peer. Commit the complete policy before starting the tunnel service.
static class AccessRules {
    static readonly Guid Forward=new("a82acc24-4ee1-4ee1-b465-fd1d25cb10a4");
    static readonly Guid Transport=new("5926dfc8-e3cf-4426-a283-dc393f5d0f9d");
    static readonly Guid Source=new("ae96897e-2e94-4bc9-b313-b27ee80e574d");
    static readonly Guid Destination=new("2d79133b-b390-45c6-8699-acaceaafed33");
    static readonly Guid Remote=new("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    static readonly Guid Protocol=new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    static readonly Guid Universal=new("eebecc03-ced4-4380-819a-2734397b2b74");
    static string Journal=>Path.Combine(Store.Data,"access-rules.txt");
    const string Library="fwpuclnt.dll";
    [DllImport(Library)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr credentials,IntPtr session,out IntPtr handle);
    [DllImport(Library)] static extern uint FwpmEngineClose0(IntPtr handle);
    [DllImport(Library)] static extern uint FwpmTransactionBegin0(IntPtr handle,uint flags);
    [DllImport(Library)] static extern uint FwpmTransactionCommit0(IntPtr handle);
    [DllImport(Library)] static extern uint FwpmTransactionAbort0(IntPtr handle);
    [DllImport(Library)] static extern uint FwpmFilterAdd0(IntPtr handle,ref Filter filter,IntPtr security,out ulong id);
    [DllImport(Library)] static extern uint FwpmFilterDeleteByKey0(IntPtr handle,ref Guid key);

    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Condition {
        [FieldOffset(0)] public Guid field;
        [FieldOffset(16)] public uint match;
        [FieldOffset(24)] public uint type;
        [FieldOffset(32)] public ulong valueData;
        public Condition(Guid key,uint value,bool except=false){
            field=key;match=except?10u:0u;type=key==Protocol?1u:3u;valueData=value;
        }
    }
    [StructLayout(LayoutKind.Explicit,Size=200)]
    struct Filter {
        [FieldOffset(0)] public Guid key;
        [FieldOffset(16)] public IntPtr name;
        [FieldOffset(32)] public uint flags;
        [FieldOffset(64)] public Guid layer;
        [FieldOffset(80)] public Guid subLayer;
        [FieldOffset(112)] public uint count;
        [FieldOffset(120)] public IntPtr conditions;
        [FieldOffset(128)] public uint action;
    }
    record Rule(Guid Layer,Condition[] Conditions){
        public Guid Key {get;}=Guid.NewGuid();
    }
    static void Check(uint code){
        if(code!=0)throw new Exception($"无法更新成员访问权限 (WFP 0x{code:X8})，请检查基本筛选引擎服务。");
    }
    static void Transaction(Action<IntPtr> work,bool dryRun=false){
        Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,IntPtr.Zero,out var engine));
        try{
            Check(FwpmTransactionBegin0(engine,0));
            try{work(engine);Check(dryRun?FwpmTransactionAbort0(engine):FwpmTransactionCommit0(engine));}
            catch{FwpmTransactionAbort0(engine);throw;}
        }finally{FwpmEngineClose0(engine);}
    }
    static uint Address(Peer peer)=>0x0A4D0000u+(uint)peer.Id;
    public static void Apply(Peer[] members,bool dryRun=false){
        if(!dryRun)Clear();
        var rules=new List<Rule>();
        foreach(var member in members){
            var ip=Address(member);
            if(member.Policy==Access.GatewayOnly){
                rules.Add(new(Forward,new[]{new Condition(Source,ip)}));
                rules.Add(new(Forward,new[]{new Condition(Destination,ip)}));
            }else if(member.Policy==Access.Selected){
                var target=Address(members.Single(m=>m.Key==member.TargetKey));
                rules.Add(new(Forward,new[]{new Condition(Source,ip),new Condition(Destination,target,true)}));
                rules.Add(new(Forward,new[]{new Condition(Source,target,true),new Condition(Destination,ip)}));
                rules.Add(new(Transport,new[]{new Condition(Remote,ip),new Condition(Protocol,1,true)}));
            }
        }
        if(rules.Count==0)return;
        // Survive a GUI crash while the separate WireGuard service is still up.
        if(!dryRun)File.WriteAllLines(Journal,rules.Select(r=>r.Key.ToString()));
        Transaction(engine=>{
            foreach(var rule in rules){
                var pin=GCHandle.Alloc(rule.Conditions,GCHandleType.Pinned);
                var name=Marshal.StringToHGlobalUni("LinkNat01 member access");
                try{
                    var filter=new Filter{key=rule.Key,name=name,flags=1,layer=rule.Layer,subLayer=Universal,
                        count=(uint)rule.Conditions.Length,conditions=pin.AddrOfPinnedObject(),action=4097};
                    Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out _));
                }finally{Marshal.FreeHGlobal(name);pin.Free();}
            }
        },dryRun);
    }
    public static void Clear(){
        if(!File.Exists(Journal))return;
        Transaction(engine=>{
            foreach(var line in File.ReadAllLines(Journal)){
                var key=Guid.Parse(line);
                uint code=FwpmFilterDeleteByKey0(engine,ref key);
                if(code!=0x80320003)Check(code);
            }
        });
        File.Delete(Journal);
    }
}
