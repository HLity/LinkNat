package xyz.hlity.linknat;

import android.app.*;
import android.content.Intent;
import android.net.VpnService;
import android.os.*;
import com.easytier.jni.EasyTierJNI;
import java.io.IOException;
import java.util.concurrent.*;
import org.json.*;

public final class LinkVpn extends VpnService {
    private Network net;
    private ParcelFileDescriptor tun;
    private ScheduledFuture<?> task;
    private volatile boolean closed;
    private String active="";
    private long refresh;
    @Override public int onStartCommand(Intent intent,int flags,int startId){
        if(task!=null&&!closed)return START_NOT_STICKY;
        net=Network.instance;
        if(net==null||!net.starting||net.stopping){stopSelf(startId);return START_NOT_STICKY;}
        closed=false;
        net.service=this;
        String channel="network";
        getSystemService(NotificationManager.class).createNotificationChannel(
            new NotificationChannel(channel,"网络连接",NotificationManager.IMPORTANCE_LOW));
        var open=PendingIntent.getActivity(this,0,new Intent(this,Main.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),PendingIntent.FLAG_IMMUTABLE);
        startForeground(1,new Notification.Builder(this,channel).setSmallIcon(R.drawable.mark)
            .setContentTitle("LinkNat").setContentText(net.mode()+" · 10.78.0.0/24").setContentIntent(open).setOngoing(true).build());
        task=net.worker.scheduleWithFixedDelay(this::tick,0,1,TimeUnit.SECONDS);
        return START_NOT_STICKY;
    }
    private static int ip(JSONObject inet){
        JSONObject addr=inet==null?null:inet.optJSONObject("address");
        return addr==null?0:addr.optInt("addr");
    }
    private String localEndpoint(){
        var cm=getSystemService(android.net.ConnectivityManager.class);
        var activeNetwork=cm.getActiveNetwork();
        if(activeNetwork==null)return "";
        var links=cm.getLinkProperties(activeNetwork);
        if(links!=null)for(var link:links.getLinkAddresses()){
            var ip=link.getAddress();
            if(ip instanceof java.net.Inet4Address&&!ip.isLoopbackAddress()&&!ip.isLinkLocalAddress()
                &&!ip.getHostAddress().startsWith("10.78.0."))return ip.getHostAddress()+":"+net.port();
        }
        return "";
    }
    private void tick(){
        if(closed)return;
        try{
            if(active.isEmpty()||net.hosted()&&SystemClock.elapsedRealtime()>=refresh){
                refresh=SystemClock.elapsedRealtime()+15000;
                String next;
                try{next=net.config();if(closed)return;net.issue="";}
                catch(Exception e){
                    if(closed)return;
                    if(active.isEmpty())throw e;
                    net.issue="地址同步失败，请检查网络和邀请码";
                    next=active;
                }
                if(closed)return;
                if(!next.equals(active)&&(net.members==0||active.isEmpty()||!identity(active).equals(identity(next)))){
                    release();
                    if(closed)return;
                    if(EasyTierJNI.runNetworkInstance(next)!=0)throw new IOException("网络核心启动失败");
                    active=next;
                    if(closed)return;
                    net.up=true;net.starting=false;
                }
            }
            String json=EasyTierJNI.collectNetworkInfos(10);
            if(json==null||closed)return;
            JSONObject root=new JSONObject(json);
            JSONObject map=root.optJSONObject("map");
            JSONObject info=(map==null?root:map).optJSONObject("LinkNat");
            if(info==null)return;
            if(info.optJSONObject("detail")!=null)info=info.getJSONObject("detail");
            JSONObject me=info.optJSONObject("my_node_info");
            if(me==null)return;
            int local=ip(me.optJSONObject("virtual_ipv4"));
            if((local>>>8)!=0x0a4e00)return;
            String address="10.78.0."+(local&255);
            if(!address.equals(net.address)){
                if(closed)return;
                var next=new Builder().setSession("LinkNat").setMtu(1360).addAddress(address,24)
                    .addRoute("10.78.0.0",24).establish();
                if(next==null)throw new IOException("请重新授权 VPN");
                if(closed){next.close();return;}
                if(tun!=null)tun.close();
                tun=next;
                if(EasyTierJNI.setTunFd("LinkNat",tun.getFd())!=0)throw new IOException("无法接入虚拟网卡");
                net.stopSpeed();net.address=address;
            }
            if(net.creating())net.localEndpoint=localEndpoint();
            JSONArray routes=info.optJSONArray("routes");
            var online=new java.util.LinkedHashMap<String,String>();
            if(routes!=null)for(int i=0;i<routes.length();i++){
                JSONObject route=routes.getJSONObject(i);
                int remote=ip(route.optJSONObject("ipv4_addr"));
                if(remote!=local&&(remote>>>8)==0x0a4e00)
                    online.put("10.78.0."+(remote&255),route.optString("hostname","成员"));
            }
            if(net.members>0&&online.isEmpty())refresh=0;
            net.online=online;
            net.ensureSpeed();
            net.members=online.size();
            net.summary=net.members+" 位远端成员";
        }catch(Exception|LinkageError e){
            if(closed)return;
            net.issue=e instanceof IOException&&e.getMessage()!=null?e.getMessage():"连接失败，请检查 VPN 授权和网络配置";
            shutdown();
        }
    }
    private String identity(String config){return config.split("\\[\\[peer\\]\\]|\\[flags\\]",2)[0];}
    private void release(){
        net.stopSpeed();
        if(!active.isEmpty()){
            try{EasyTierJNI.deleteNetworkInstance("LinkNat");}catch(Exception|LinkageError ignored){}
            active="";
        }
        if(tun!=null){try{tun.close();}catch(IOException ignored){}tun=null;}
        net.address="";net.localEndpoint="";net.members=0;net.summary="";net.online=java.util.Collections.emptyMap();
    }
    // Android may keep a VPN service bound after stopSelf. Release before waiting for destruction.
    synchronized void shutdown(){
        if(closed||net==null||net.service!=this)return;
        closed=true;
        net.stopping=true;
        if(task!=null)task.cancel(false);
        net.worker.execute(()->{
            release();
            new Handler(Looper.getMainLooper()).post(()->{
                if(net.service!=this)return;
                stopForeground(STOP_FOREGROUND_REMOVE);
                stopSelf();
                net.service=null;
                net.starting=false;net.up=false;net.stopping=false;
            });
        });
    }
    @Override public void onRevoke(){shutdown();}
    @Override public void onDestroy(){shutdown();super.onDestroy();}
}
