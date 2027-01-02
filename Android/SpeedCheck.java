package xyz.hlity.linknat;

import java.net.InetAddress;

class SpeedCheck {
    public static void main(String[] args)throws Exception{
        try(var server=new SpeedServer()){
            InetAddress ip=InetAddress.getByName("127.0.0.1");
            server.serve(ip,"127.0.0.1"::equals,7);
            System.out.println("All requested transfers completed");
        }
    }
}
