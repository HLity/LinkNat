package xyz.hlity.linknat;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import com.wireguard.android.backend.GoBackend;
import com.wireguard.android.backend.Tunnel;
import com.wireguard.config.Config;
import com.wireguard.crypto.Key;
import com.wireguard.crypto.KeyPair;
import org.json.JSONObject;
import javax.crypto.*;
import javax.crypto.spec.*;
import javax.net.ssl.HttpsURLConnection;
import java.io.*;
import java.net.URL;
import java.security.KeyStore;
import java.util.*;
import java.util.concurrent.*;
import static java.nio.charset.StandardCharsets.UTF_8;

final class Network implements Tunnel {
    private static Network instance;
    static synchronized Network get(Context ctx) throws Exception {
        if(instance==null)instance=new Network(ctx.getApplicationContext());
        return instance;
    }
    final ScheduledExecutorService worker=Executors.newSingleThreadScheduledExecutor();
    final GoBackend backend;
    final SharedPreferences prefs;
    final SecretKey vault;
    final KeyPair pair;
    final String publicKey;
    volatile boolean up,busy;
    volatile String endpoint="",issue="",summary="";
    volatile long handshake;
    private long refresh;
    private byte[] master;
    private String gateway,server,local;
    static String b64(byte[] b){return Base64.getEncoder().encodeToString(b);}
    static byte[] bytes(String s){return s.getBytes(UTF_8);}
    Network(Context ctx) throws Exception {
        prefs=ctx.getSharedPreferences("linknat",Context.MODE_PRIVATE);
        KeyStore ks=KeyStore.getInstance("AndroidKeyStore");ks.load(null);
        if(!ks.containsAlias("linknat-device")){
            KeyGenerator gen=KeyGenerator.getInstance("AES","AndroidKeyStore");
            gen.init(new KeyGenParameterSpec.Builder("linknat-device",KeyProperties.PURPOSE_ENCRYPT|KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes("GCM").setEncryptionPaddings("NoPadding").build());
            gen.generateKey();
        }
        vault=(SecretKey)ks.getKey("linknat-device",null);
        String saved=prefs.getString("device","");
        if(saved.isEmpty()){
            pair=new KeyPair();
            if(!prefs.edit().putString("device",seal(pair.getPrivateKey().toBase64())).commit())
                throw new IOException("无法保存本机身份");
        }else pair=new KeyPair(Key.fromBase64(open(saved)));
        publicKey=pair.getPublicKey().toBase64();
        backend=new GoBackend(ctx);
        worker.scheduleWithFixedDelay(this::poll,2,4,TimeUnit.SECONDS);
    }
    String seal(String text) throws Exception {
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");c.init(Cipher.ENCRYPT_MODE,vault);
        return b64(c.getIV())+":"+b64(c.doFinal(bytes(text)));
    }
    String open(String text) throws Exception {
        String[] s=text.split(":");
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE,vault,new GCMParameterSpec(128,Base64.getDecoder().decode(s[0])));
        return new String(c.doFinal(Base64.getDecoder().decode(s[1])),UTF_8);
    }
    public String getName(){return "LinkNat";}
    public void onStateChange(State s){up=s==State.UP;if(!up){summary="";handshake=0;}}
    static String valid(String ep) throws IOException {
        if(!ep.matches("(?:[0-9]{1,3}\\.){3}[0-9]{1,3}:[0-9]{1,5}"))throw new IOException("请填写 IPv4:端口");
        String[] parts=ep.split("[.:]");
        for(int i=0;i<5;i++){
            int n=Integer.parseInt(parts[i]);
            if(!String.valueOf(n).equals(parts[i])||n>(i==4?65535:255)||(i==0&&(n==0||n==127||n>=224))||(i==4&&n==0))
                throw new IOException("网关地址无效");
        }
        return ep;
    }
    void save(boolean sync,String host,String ip,String pub,String id,String password) throws Exception {
        if(!id.matches("[1-9][0-9]{0,2}")||Integer.parseInt(id)<2||Integer.parseInt(id)>254)
            throw new IOException("虚拟地址末段应为 2 至 254");
        if(!pub.matches("[A-Za-z0-9+/]{43}=")||pub.equals(publicKey)||!Key.fromBase64(pub).toBase64().equals(pub))
            throw new IOException("请填写网关公钥，不能是本机公钥");
        host=host.toLowerCase(Locale.ROOT).replaceFirst("^https://","").replaceFirst("/+$","");
        String secret="";
        if(sync){
            if(!host.matches("[a-z0-9.-]+\\.[a-z]{2,63}")||host.length()>253)throw new IOException("请填写同步服务器域名");
            if(password.isEmpty()&&host.equals(prefs.getString("host",""))&&pub.equals(prefs.getString("pub","")))
                secret=prefs.getString("secret","");
            if(!password.isEmpty()){
                PBEKeySpec spec=new PBEKeySpec(password.toCharArray(),bytes("LinkNat/v1/"+host+"/"+pub),600000,256);
                try{secret=seal(b64(SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).getEncoded()));}
                finally{spec.clearPassword();}
            }
            if(secret.isEmpty())throw new IOException("请输入网络密码");
        }else valid(ip);
        if(!prefs.edit().putBoolean("sync",sync).putString("host",host).putString("pub",pub).putString("id",id)
            .putString("ip",ip).putString("secret",secret).commit())throw new IOException("保存失败");
        issue="";endpoint="";
    }
    byte[] derive(String purpose) throws Exception {
        Mac mac=Mac.getInstance("HmacSHA256");mac.init(new SecretKeySpec(master,"HmacSHA256"));return mac.doFinal(bytes(purpose));
    }
    String fetch() throws Exception {
        StringBuilder hex=new StringBuilder();
        for(byte b:derive("room/"+gateway))hex.append(String.format(Locale.ROOT,"%02x",b&255));
        String room=hex.toString();
        HttpsURLConnection conn=(HttpsURLConnection)new URL("https://"+server+"/v1/endpoint").openConnection();
        conn.setConnectTimeout(7000);conn.setReadTimeout(7000);conn.setInstanceFollowRedirects(false);
        conn.setRequestMethod("POST");conn.setDoOutput(true);conn.setRequestProperty("Content-Type","application/json");
        byte[] buf=new byte[129];int count=0;
        try{
            try(OutputStream out=conn.getOutputStream()){out.write(bytes(new JSONObject().put("room",room).toString()));}
            int code=conn.getResponseCode();
            if(code==404)throw new IOException("未找到映射，请检查网关、密码与公钥");
            if(code!=200)throw new IOException("同步失败 · HTTP "+code);
            try(InputStream in=conn.getInputStream()){
                while(count<buf.length){int n=in.read(buf,count,buf.length-count);if(n<0)break;count+=n;}
            }
        }finally{conn.disconnect();}
        if(count<36||count>128)throw new IOException("同步数据无效");
        Cipher c=Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE,new SecretKeySpec(derive("endpoint/"+gateway),"AES"),new GCMParameterSpec(128,buf,0,12));
        c.updateAAD(bytes(room));
        byte[] cipher=new byte[count-12];
        System.arraycopy(buf,28,cipher,0,count-28);System.arraycopy(buf,12,cipher,count-28,16);
        String[] fields=new String(c.doFinal(cipher),UTF_8).split(" ");
        long now=System.currentTimeMillis()/1000,stamp=Long.parseLong(fields[0]);
        if(fields.length!=2||stamp<now-100||stamp>now+60)throw new IOException("映射过期，请核对系统时间");
        return valid(fields[1]);
    }
    void connect() throws Exception {
        gateway=prefs.getString("pub","");local=prefs.getString("id","");server=prefs.getString("host","");
        master=prefs.getBoolean("sync",false)?Base64.getDecoder().decode(open(prefs.getString("secret",""))):null;
        issue="";apply(master==null?valid(prefs.getString("ip","")):fetch());
        refresh=android.os.SystemClock.elapsedRealtime()+15000;
    }
    void apply(String ep) throws Exception {
        String config="[Interface]\nAddress = 10.77.0."+local+"/32\nMTU = 1280\nPrivateKey = "+pair.getPrivateKey().toBase64()
            +"\n[Peer]\nPublicKey = "+gateway+"\nEndpoint = "+ep+"\nAllowedIPs = 10.77.0.0/24\nPersistentKeepalive = 25\n"
            +(master==null?"":"PresharedKey = "+b64(derive("peer/"+publicKey))+"\n");
        backend.setState(this,State.UP,Config.parse(new ByteArrayInputStream(bytes(config))));
        endpoint=ep;
    }
    void disconnect() throws Exception {backend.setState(this,State.DOWN,null);master=null;endpoint="";issue="";}
    void poll(){
        if(!up||busy)return;
        try{
            var stats=backend.getStatistics(this);
            var peer=stats.peer(Key.fromBase64(gateway));
            handshake=peer==null?0:peer.latestHandshakeEpochMillis();
            summary=String.format(Locale.ROOT,"接收 %.1f KB     发送 %.1f KB",stats.totalRx()/1024d,stats.totalTx()/1024d);
            long now=android.os.SystemClock.elapsedRealtime();
            if(master!=null&&now>=refresh){
                refresh=now+15000;
                String next=fetch();
                if(up&&!busy&&!next.equals(endpoint))apply(next);
                issue="";
            }
        }catch(Exception e){issue="读取状态或同步失败，正在重试";}
    }
}
