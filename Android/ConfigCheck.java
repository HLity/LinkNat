package xyz.hlity.linknat;

import java.nio.file.*;
import java.util.TreeSet;

class ConfigCheck {
    public static void main(String[] args)throws Exception{
        if(args.length==3&&args[0].equals("--loopback")){
            var urls=new TreeSet<String>();
            urls.add("udp://127.0.0.1:"+Integer.parseInt(args[1]));
            Path file=Files.createTempFile("linknat-local-", ".toml");
            try{
                // Desktop loopback simulation has no Android VpnService to attach.
                Files.writeString(file,Network.toml("UDP+TCP","Phone","ipv4 = \"10.78.0.5/24\"","test-only",urls,0)
                    .replace("no_tun = false","no_tun = true"));
                var core=new ProcessBuilder(args[2],"-c",file.toString(),"--stun-servers","--disable-p2p","true").inheritIO().start();
                try{Thread.sleep(6000);}finally{core.destroyForcibly().waitFor();}
            }finally{Files.deleteIfExists(file);}
            return;
        }
        for(String mode:new String[]{"TCP","UDP","UDP+TCP"}){
            var urls=new TreeSet<String>();
            if(mode.contains("TCP"))urls.add("tcp://192.0.2.1:31880");
            if(mode.contains("UDP"))urls.add("udp://192.0.2.1:31881");
            String host="ipv4 = \"10.78.0.1/24\"";
            for(String ip:new String[]{"dhcp = \"10.78.0.0/24\"","ipv4 = \"10.78.0.5/24\"",host}){
                Path file=Files.createTempFile("linknat-check-", ".toml");
                try{
                    boolean create=ip.equals(host);
                    String config=Network.toml(mode,Network.checkName("手机\"A\\B"),ip,"test-only",create?new TreeSet<>():urls,create?31880:0);
                    if(!config.contains("[flags]\nno_tun = false\n"))throw new AssertionError("VPN must receive virtual peer traffic");
                    if(!config.contains("hostname = \"手机\\\"A\\\\B\""))throw new AssertionError("name");
                    if(!create&&mode.equals("UDP+TCP")&&config.indexOf("udp://")>config.indexOf("tcp://"))
                        throw new AssertionError("UDP order");
                    for(String proto:new String[]{"tcp","udp"}){
                        if(config.contains(proto+"://0.0.0.0:31880")!=(create&&mode.contains(proto.toUpperCase())))
                            throw new AssertionError(mode+" "+ip);
                    }
                    Files.writeString(file,config);
                    var p=new ProcessBuilder(args[0],"--config-file",file.toString(),"--check-config").inheritIO().start();
                    if(p.waitFor()!=0)throw new AssertionError(mode+" "+ip);
                }finally{Files.deleteIfExists(file);}
            }
        }
    }
}
