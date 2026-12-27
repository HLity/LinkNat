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
    volatile String address="",issue="",summary="";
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
        String[] s=prefs.getString("credential2","").split(":");
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE,vault,new GCMParameterSpec(128,Base64.getDecoder().decode(s[0])));
        return new String(c.doFinal(Base64.getDecoder().decode(s[1])),UTF_8);
    }
    boolean hosted(){return prefs.getBoolean("hosted",true);}
    String mode(){return prefs.getString("mode","UDP+TCP");}
    String server(){return prefs.getString("directory","");}
    String endpoint(){return hosted()?server():prefs.getString("primary","");}
    boolean configured(){return prefs.contains("credential2");}
    static String valid(String ep) throws IOException {
        if(!ep.matches("[a-zA-Z0-9.-]{1,253}:[0-9]{1,5}"))throw new IOException("地址格式应为 IPv4 或域名:端口");
        int port=Integer.parseInt(ep.substring(ep.indexOf(':')+1));
        if(port<1||port>65535)throw new IOException("端口范围为 1 至 65535");
        return ep;
    }
    void save(boolean sync,String host,String primary,String udp,String mode,String pass) throws Exception {
        host=host.toLowerCase(Locale.ROOT).replaceFirst("^https://","").replaceFirst("/+$","");
        if(sync){
            if(!host.matches("[a-z0-9.-]+\\.[a-z]{2,63}")||host.length()>253)throw new IOException("请填写同步服务器域名");
        }else{
            valid(primary);
            if(mode.equals("UDP+TCP")&&!udp.isEmpty())valid(udp);
        }
        boolean same=hosted()==sync&&(!sync||host.equals(server()));
        String credential=same?prefs.getString("credential2",""):"";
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
        if(!prefs.edit().putBoolean("hosted",sync).putString("directory",host).putString("primary",primary)
            .putString("secondary",udp).putString("mode",mode).putString("credential2",credential)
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
    String config() throws Exception {
        String key,ip;
        TreeSet<String> urls=new TreeSet<>();
        if(hosted()){
            JSONObject room=fetch();
            key=room.getString("key");
            int id=room.getInt("id");
            if(id<1||id>254||!key.matches("[A-F0-9]{64}"))throw new IOException("网络配置无效");
            ip="ipv4 = \"10.78.0."+id+"/24\"";
            JSONArray peers=room.getJSONArray("peers");
            for(int i=0;i<peers.length();i++){
                String url=peers.getString(i);
                if(!url.matches("(tcp|udp)://[0-9.]+:[0-9]+"))throw new IOException("成员地址无效");
                if(mode().contains(url.substring(0,3).toUpperCase(Locale.ROOT)))
                    urls.add(url.substring(0,6)+valid(url.substring(6)));
            }
        }else{
            key=open();ip="dhcp = \"10.78.0.0/24\"";
            String second=prefs.getString("secondary","");
            if(mode().contains("TCP"))urls.add("tcp://"+valid(endpoint()));
            if(mode().contains("UDP"))urls.add("udp://"+valid(mode().equals("UDP")||second.isEmpty()?endpoint():second));
        }
        return toml(mode(),prefs.getString("node","").substring(0,6),ip,key,urls);
    }
    static String toml(String mode,String node,String ip,String key,Set<String> urls){
        StringBuilder t=new StringBuilder("instance_name = \"LinkNat\"\nhostname = \"Android-"+node
            +"\"\n"+ip+"\nlisteners = []\n[network_identity]\nnetwork_name = \"LinkNat-1\"\nnetwork_secret = \""+key+"\"\n");
        for(String url:urls)t.append("[[peer]]\nuri = \"").append(url).append("\"\n");
        return t+"[flags]\nno_tun = true\nenable_ipv6 = false\nbind_device = false\nprivate_mode = true\nenable_encryption = true\n"
            +"default_protocol = \""+(mode.equals("UDP")?"udp":"tcp")+"\"\ndisable_sym_hole_punching = true\n"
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
