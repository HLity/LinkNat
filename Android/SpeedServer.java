package xyz.hlity.linknat;

import java.io.*;
import java.net.*;
import java.nio.ByteBuffer;
import java.security.SecureRandom;
import java.util.concurrent.TimeUnit;

// Only accept current virtual peers. Wire format: Preview/Bandwidth.cs.
final class SpeedServer implements AutoCloseable {
    static final int PORT=37861, BLOCKS=10000;
    private volatile ServerSocket listener;
    private volatile Socket tcp;
    private volatile DatagramSocket udp;
    private volatile boolean closed;
    private volatile String state="";
    String status(){return state;}
    boolean running(){return !closed;}
    @Override public void close(){
        closed=true;
        try{if(listener!=null)listener.close();}catch(IOException ignored){}
        try{if(tcp!=null)tcp.close();}catch(IOException ignored){}
        if(udp!=null)udp.close();
    }
    void start(String local,java.util.function.Predicate<String> allowed){
        state="正在准备";
        new Thread(()->{
            try{
                serve(InetAddress.getByName(local),allowed,0);
            }catch(Exception ex){
                if(!closed)state="监听失败，正在重试";
            }finally{close();}
        },"LinkNat speed").start();
    }
    private static void expect(DataInputStream in,int code)throws IOException{
        if(in.readUnsignedByte()!=code)throw new IOException();
    }
    void serve(InetAddress local,java.util.function.Predicate<String> allowed,int runs)throws IOException,InterruptedException{
        listener=new ServerSocket();
        if(closed){listener.close();return;}
        listener.setReuseAddress(true);
        listener.bind(new InetSocketAddress(local,PORT),2);
        if(runs>0)listener.setSoTimeout(45000);
        state="已就绪";
        var watchdog=java.util.concurrent.Executors.newSingleThreadScheduledExecutor();
        try{
            while(!closed){
                try(Socket peer=listener.accept()){
                    tcp=peer;
                    if(closed)return;
                    String source=peer.getInetAddress().getHostAddress();
                    if(!allowed.test(source)){
                        state="非在线成员："+source;
                        continue;
                    }
                    state="正在握手 · "+source;
                    var timeout=watchdog.schedule(()->{try{peer.close();}catch(IOException ignored){}},4,TimeUnit.MINUTES);
                    try{
                        exchange(local,peer.getInetAddress());
                        state="测速完成 · 已就绪";
                        if(runs>0&&--runs==0)return;
                    }catch(IOException e){
                        if(runs>0)throw e;
                        state=(e instanceof SocketTimeoutException?"超时：":"中断：")+state;
                    }finally{
                        timeout.cancel(false);
                        if(udp!=null)udp.close();
                    }
                }
            }
        }finally{
            watchdog.shutdownNow();
        }
    }
    private void exchange(InetAddress local,InetAddress remote)throws IOException,InterruptedException{
        tcp.setSoTimeout(15000);tcp.setTcpNoDelay(true);
        DataInputStream in=new DataInputStream(tcp.getInputStream());
        OutputStream out=tcp.getOutputStream();
        if(in.readInt()!=0x4c4e5401)throw new IOException();
        int mask=in.readUnsignedByte(),key=in.readInt();
        if((mask<1||mask>15)&&mask!=16&&mask!=32&&mask!=68&&mask!=72)throw new IOException();
        boolean paced=(mask&64)!=0;
        if((mask&44)!=0){
            udp=new DatagramSocket(new InetSocketAddress(local,PORT));
            udp.setReceiveBufferSize(4*1024*1024);
            udp.setSoTimeout(paced||mask==32?20:100);
            udp.connect(remote,tcp.getPort());
        }
        out.write(1);
        if(mask==16){
            state="TCP 延迟测试";
            for(int n=1;n<=12;n++){expect(in,n);out.write(n);}
            return;
        }
        if(mask==32){
            state="UDP 延迟测试";
            byte[] msg=new byte[6];
            DatagramPacket echo=new DatagramPacket(msg,msg.length);
            long deadline=System.nanoTime()+TimeUnit.SECONDS.toNanos(20);
            while(!closed&&in.available()==0&&System.nanoTime()<deadline){
                echo.setLength(msg.length);
                try{udp.receive(echo);}catch(SocketTimeoutException timeout){continue;}
                if(echo.getLength()==5&&ByteBuffer.wrap(msg).getInt()==key)udp.send(echo);
            }
            expect(in,0);
            return;
        }
        for(int i=0;!closed&&i<4;i++){
            if((mask&(1<<i))==0)continue;
            boolean send=i%2!=0;
            state=(i<2?"TCP":"UDP")+(send?" 发送":" 接收")+" 10 MB";
            byte[] data=new byte[i<2?50000:1008];
            if(send)new SecureRandom().nextBytes(data);
            if(i<2){
                for(int n=0;n<200;n++){
                    if(send)out.write(data);else in.readFully(data);
                }
                if(send)expect(in,2);else out.write(2);
                continue;
            }
            ByteBuffer buf=ByteBuffer.wrap(data);
            int tag=key^i,total=0,rate=4000;
            byte[] received=new byte[BLOCKS];
            DatagramPacket packet=new DatagramPacket(data,data.length,remote,tcp.getPort());
            long limit=System.nanoTime()+TimeUnit.SECONDS.toNanos(90);
            for(int pass=0;!closed&&pass<24;pass++){
                if(System.nanoTime()>limit)throw new SocketTimeoutException();
                int start=paced&&pass<5?pass*2000:0;
                int stop=paced&&pass<5?start+2000:BLOCKS;
                if(send){
                    buf.putInt(0,tag);
                    int count=0;
                    long began=System.nanoTime();
                    for(int n=start;n<stop;n++){
                        if(received[n]!=0)continue;
                        buf.putInt(4,n);udp.send(packet);
                        if(++count%16==0){
                            long delay=began+count*1000000000L/rate-System.nanoTime();
                            if(delay>0)TimeUnit.NANOSECONDS.sleep(delay);
                        }
                    }
                    out.write(3);in.readFully(received);
                    total=0;for(byte b:received)if(b==1)total++;
                }else{
                    long end=Long.MAX_VALUE;
                    while(total<stop&&System.nanoTime()<end){
                        if(System.nanoTime()>limit)throw new SocketTimeoutException();
                        if(end==Long.MAX_VALUE&&in.available()>0){
                            expect(in,3);end=System.nanoTime()+(paced?100000000L:200000000L);
                        }
                        packet.setLength(data.length);
                        try{udp.receive(packet);}catch(SocketTimeoutException timeout){continue;}
                        if(packet.getLength()!=1008||buf.getInt(0)!=tag)continue;
                        int n=buf.getInt(4);
                        if(n>=0&&n<BLOCKS&&received[n]==0){received[n]=1;total++;}
                    }
                    if(end==Long.MAX_VALUE)expect(in,3);
                    out.write(received);
                }
                if(paced){
                    int lost=0;
                    for(int n=start;n<stop;n++)if(received[n]!=1)lost++;
                    rate=lost>20?Math.max(500,rate/2):lost>0?Math.max(500,rate*4/5):Math.min(32000,rate*3/2);
                }
                if(total==BLOCKS)break;
                if(total==0&&pass>=1)throw new IOException();
            }
            if(total!=BLOCKS)throw new IOException();
        }
    }
}
