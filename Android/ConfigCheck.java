package xyz.hlity.linknat;

import java.nio.file.*;
import java.util.TreeSet;

class ConfigCheck {
    public static void main(String[] args)throws Exception{
        for(String mode:new String[]{"TCP","UDP","UDP+TCP"}){
            var urls=new TreeSet<String>();
            if(mode.contains("TCP"))urls.add("tcp://192.0.2.1:31880");
            if(mode.contains("UDP"))urls.add("udp://192.0.2.1:31881");
            for(String ip:new String[]{"dhcp = \"10.78.0.0/24\"","ipv4 = \"10.78.0.5/24\""}){
                Path file=Files.createTempFile("linknat-check-", ".toml");
                try{
                    Files.writeString(file,Network.toml(mode,"sample",ip,"test-only",urls));
                    var p=new ProcessBuilder(args[0],"--config-file",file.toString(),"--check-config").inheritIO().start();
                    if(p.waitFor()!=0)throw new AssertionError(mode+" "+ip);
                }finally{Files.deleteIfExists(file);}
            }
        }
    }
}
