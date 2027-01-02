package xyz.hlity.linknat;

import android.content.*;
import android.security.keystore.*;
import java.io.*;
import java.net.URL;
import java.security.KeyStore;
import java.util.*;
import java.util.concurrent.*;
import javax.crypto.*;
import javax.crypto.spec.*;
import javax.net.ssl.HttpsURLConnection;
import org.json.*;
import static java.nio.charset.StandardCharsets.UTF_8;

final class Network {
    static Network instance;
    static synchronized Network get(Context ctx) throws Exception {
        if(instance==null)instance=new Network(ctx.getApplicationContext());
        return instance;
    }
    final ScheduledExecutorService worker=Executors.newSingleThreadScheduledExecutor();
    final Context ctx;
    final SharedPreferences prefs;
    final SecretKey vault;
    volatile boolean up,busy,starting,stopping;
    volatile LinkVpn service;
    volatile String address="",issue="",summary="",localEndpoint="";
    volatile String waitingReason="";
    volatile Map<String,String> online=Collections.emptyMap();
    volatile SpeedServer speed;
    synchronized void stopSpeed(){
        if(speed!=null)speed.close();
        speed=null;
    }
    synchronized void ensureSpeed(){
        if(!up||stopping||address.isEmpty()||speed!=null&&speed.running())return;
        stopSpeed();
        speed=new SpeedServer();
        speed.start(address,peer->online.containsKey(peer));
    }
    volatile int members;
    Network(Context app) throws Exception {
        ctx=app;
        prefs=ctx.getSharedPreferences("linknat",Context.MODE_PRIVATE);
        KeyStore ks=KeyStore.getInstance("AndroidKeyStore");ks.load(null);
        if(!ks.containsAlias("linknat-device")){
            KeyGenerator gen=KeyGenerator.getInstance("AES","AndroidKeyStore");
            gen.init(new KeyGenParameterSpec.Builder("linknat-device",KeyProperties.PURPOSE_ENCRYPT|KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes("GCM").setEncryptionPaddings("NoPadding").build());
            gen.generateKey();
        }
        vault=(SecretKey)ks.getKey("linknat-device",null);
    }
    String seal(String text) throws Exception {
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");c.init(Cipher.ENCRYPT_MODE,vault);
        return Base64.getEncoder().encodeToString(c.getIV())+":"+Base64.getEncoder().encodeToString(c.doFinal(text.getBytes(UTF_8)));
    }
    String open() throws Exception {
        String[] s=prefs.getString(creating()?"roomCredential":"credential2","").split(":");
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE,vault,new GCMParameterSpec(128,Base64.getDecoder().decode(s[0])));
        return new String(c.doFinal(Base64.getDecoder().decode(s[1])),UTF_8);
    }
    boolean creating(){return prefs.getBoolean("create",false);}
    boolean hosted(){return !creating()&&prefs.getBoolean("hosted",true);}
    String port(){return prefs.getString("port","31880");}
    String mode(){return prefs.getString("mode","UDP+TCP");}
    String device(){
        String node=prefs.getString("node","");
        return prefs.getString("device",node.length()>=6?"Android-"+node.substring(0,6):"Android");
    }
    static String checkName(String name)throws IOException{
        if(name.isBlank()||name.length()>32||name.chars().anyMatch(Character::isISOControl))
            throw new IOException("设备名称需为 1 至 32 个字符，不能含控制字符");
        return name;
    }
    String server(){return prefs.getString("directory","");}
    String endpoint(){return hosted()?server():mode().equals("UDP")?udpEndpoint():prefs.getString("primary","");}
    String udpEndpoint(){
        String udp=prefs.getString("secondary","");
        if(mode().equals("UDP")&&!prefs.contains("separateUdp"))udp="";
        return udp.isEmpty()?prefs.getString("primary",""):udp;
    }
    boolean configured(){return prefs.contains(creating()?"roomCredential":"credential2");}
    static String valid(String ep) throws IOException {
        if(!ep.matches("[a-zA-Z0-9.-]{1,253}:[0-9]{1,5}"))throw new IOException("地址格式应为 IPv4 或域名:端口");
        int port=Integer.parseInt(ep.substring(ep.indexOf(':')+1));
        if(port<1||port>65535)throw new IOException("端口范围为 1 至 65535");
        return ep;
    }
    void save(boolean create,boolean sync,String host,String primary,String udp,String mode,String pass,String port,String name) throws Exception {
        checkName(name);
        sync=!create&&sync;
        host=host.toLowerCase(Locale.ROOT).replaceFirst("^https://","").replaceFirst("/+$","");
        if(create){
            if(!port.matches("[0-9]{4,5}")||Integer.parseInt(port)<1024||Integer.parseInt(port)>65535)
                throw new IOException("监听端口范围为 1024 至 65535");
            port=Integer.toString(Integer.parseInt(port));
        }else if(sync){
            if(!host.matches("[a-z0-9.-]+\\.[a-z]{2,63}")||host.length()>253)throw new IOException("请填写同步服务器域名");
        }else{
            if(mode.contains("TCP"))valid(primary);
            if(mode.contains("UDP"))valid(udp.isEmpty()?primary:udp);
        }
        boolean same=create||prefs.getBoolean("hosted",true)==sync&&(!sync||host.equals(server()));
        String slot=create?"roomCredential":"credential2";
        String credential=same?prefs.getString(slot,""):"";
        if(!pass.isEmpty()){
            if(sync)credential=seal(pass);
            else{
                var spec=new PBEKeySpec(pass.toCharArray(),"LinkNat/Preview/1".getBytes(UTF_8),600000,256);
                try{
                    byte[] key=SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).getEncoded();
                    StringBuilder hex=new StringBuilder();
                    for(byte b:key)hex.append(String.format(Locale.ROOT,"%02X",b&255));
                    credential=seal(hex.toString());
                }finally{spec.clearPassword();}
            }
        }
        if(credential.isEmpty())throw new IOException(sync?"请填写邀请码":"请填写网络密码");
        var edit=prefs.edit().putBoolean("create",create).putString("device",name);
        if(create)edit.putString("port",port);
        else edit.putBoolean("hosted",sync).putString("directory",host).putString("primary",primary).putString("secondary",udp).putBoolean("separateUdp",true);
        if(!edit.putString("mode",mode).putString(slot,credential)
            .putString("node",prefs.getString("node",UUID.randomUUID().toString().replace("-",""))).commit())
            throw new IOException("配置保存失败");
    }
    JSONObject fetch() throws Exception {
        HttpsURLConnection conn=(HttpsURLConnection)new URL("https://"+server()+"/v2/sync").openConnection();
        conn.setConnectTimeout(7000);conn.setReadTimeout(7000);conn.setInstanceFollowRedirects(false);
        conn.setRequestMethod("POST");conn.setDoOutput(true);conn.setRequestProperty("Content-Type","application/json");
        try{
            var body=new JSONObject().put("node",prefs.getString("node","")).put("code",open());
            try(OutputStream out=conn.getOutputStream()){out.write(body.toString().getBytes(UTF_8));}
            int code=conn.getResponseCode();
            if(code==403)throw new IOException("邀请码无效或网络尚未启用");
            if(code!=200)throw new IOException("同步失败 · HTTP "+code);
            try(InputStream in=conn.getInputStream()){
                return new JSONObject(new String(in.readNBytes(65536),UTF_8));
            }
        }finally{conn.disconnect();}
    }
    static boolean publicNode(String url){
        if(!url.matches("(tcp|udp)://([0-9]{1,3}\\.){3}[0-9]{1,3}:[0-9]{1,5}"))return false;
        String[] parts=url.substring(6).split("[.:]");
        int[] b=new int[5];
        for(int i=0;i<5;i++){
            b[i]=Integer.parseInt(parts[i]);
            if(!Integer.toString(b[i]).equals(parts[i])||b[i]>(i==4?65535:255))return false;
        }
        int a=b[0],s=b[1],t=b[2];
        return b[4]>0&&a>0&&a<224&&a!=10&&a!=127&&!(a==100&&s>=64&&s<=127)
            &&!(a==169&&s==254)&&!(a==172&&s>=16&&s<=31)
            &&!(a==192&&(s==168||s==0&&(t==0||t==2)||s==88&&t==99))
            &&!(a==198&&(s==18||s==19||s==51&&t==100))&&!(a==203&&s==0&&t==113);
    }
    String config() throws Exception {
        String key,ip;
        TreeSet<String> urls=new TreeSet<>();
        if(creating()){
            key=open();ip="ipv4 = \"10.78.0.1/24\"";
        }else if(hosted()){
            JSONObject room=fetch();
            key=room.getString("key");
            int id=room.getInt("id");
            if(id<1||id>254||!key.matches("[A-F0-9]{64}"))throw new IOException("网络配置无效");
            ip="ipv4 = \"10.78.0."+id+"/24\"";
            JSONArray peers=room.getJSONArray("peers");
            for(int i=0;i<peers.length();i++){
                String url=peers.optString(i);
                if(!publicNode(url))continue;
                if(mode().contains(url.substring(0,3).toUpperCase(Locale.ROOT)))
                    urls.add(url.substring(0,6)+valid(url.substring(6)));
            }
        }else{
            key=open();ip="dhcp = \"10.78.0.0/24\"";
            if(mode().contains("TCP"))urls.add("tcp://"+valid(endpoint()));
            if(mode().contains("UDP"))urls.add("udp://"+valid(udpEndpoint()));
        }
        boolean udp=urls.stream().anyMatch(s->s.startsWith("udp://"));
        boolean tcp=urls.stream().anyMatch(s->s.startsWith("tcp://"));
        waitingReason=creating()?"":urls.isEmpty()?"等待有效的成员地址，每 15 秒重试":
            "已获取 "+(udp&&tcp?"UDP 和 TCP":udp?"UDP":"TCP")+" 地址，尚未建立连接";
        return toml(mode(),checkName(device()),ip,key,urls,creating()?Integer.parseInt(port()):0);
    }
    static String toml(String mode,String node,String ip,String key,Set<String> urls,int port){
        StringJoiner listeners=new StringJoiner(", ");
        if(port>0){
            if(mode.contains("TCP"))listeners.add("\"tcp://0.0.0.0:"+port+"\"");
            if(mode.contains("UDP"))listeners.add("\"udp://0.0.0.0:"+port+"\"");
        }
        StringBuilder t=new StringBuilder("instance_name = \"LinkNat\"\nhostname = \""+node.replace("\\","\\\\").replace("\"","\\\"")
            +"\"\n"+ip+"\nlisteners = ["+listeners+"]\n[network_identity]\nnetwork_name = \"LinkNat-1\"\nnetwork_secret = \""+key+"\"\n");
        for(String scheme:new String[]{"udp://","tcp://"})for(String url:urls)
            if(url.startsWith(scheme))t.append("[[peer]]\nuri = \"").append(url).append("\"\n");
        // LinkVpn supplies the Android TUN fd. Proxy-only mode rewrites inbound
        // virtual destinations to localhost and loses the original peer address.
        return t+"[flags]\nno_tun = false\nenable_ipv6 = false\nbind_device = false\nprivate_mode = true\nenable_encryption = true\n"
            +"default_protocol = \""+(mode.contains("UDP")?"udp":"tcp")+"\"\ndisable_sym_hole_punching = true\n"
            +"disable_tcp_hole_punching = "+mode.equals("UDP")+"\ndisable_udp_hole_punching = "+mode.equals("TCP")+"\n";
    }
    synchronized void connect(){
        if(up||starting||stopping||service!=null)return;
        issue="";starting=true;
        try{ctx.startForegroundService(new Intent(ctx,LinkVpn.class));}
        catch(RuntimeException e){starting=false;throw e;}
    }
    void disconnect(){
        LinkVpn current=service;
        if(current!=null)current.shutdown();
    }
}
