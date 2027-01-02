package xyz.hlity.linknat;

import android.app.*;
import android.animation.*;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.graphics.drawable.*;
import android.net.VpnService;
import android.os.*;
import android.text.InputType;
import android.view.*;
import android.widget.*;
import java.io.IOException;
import java.nio.charset.StandardCharsets;

public final class Main extends Activity {
    static final int SETTINGS=2,THEME=3,ABOUT=4;
    final android.window.OnBackInvokedCallback back=()->render(SETTINGS);
    boolean backRegistered;
    Network net;
    int page,bg,card,ink,muted,accent,tint,field,highlight;
    final String[] colors={"深紫","晴蓝","青松","莓红","琥珀","石墨"};
    final int[] palette={0xff6d5a91,0xff205ec2,0xff146a60,0xff983d66,0xff985214,0xff505965};
    PopupWindow menu;
    boolean dark,monet;
    int selectedAccent;
    LinearLayout root,body,nav;
    ScrollView scroll;
    TextView state,stats,action,remote,notice,localIp;
    LinearLayout members;
    TextView speedState;
    java.util.Map<String,String> displayed;
    final Handler handler=new Handler(Looper.getMainLooper());
    final Runnable tick=new Runnable(){public void run(){update();handler.postDelayed(this,1000);}};
    int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    LinearLayout box(boolean horizontal){
        LinearLayout v=new LinearLayout(this);v.setOrientation(horizontal?LinearLayout.HORIZONTAL:LinearLayout.VERTICAL);
        v.setGravity(Gravity.CENTER_VERTICAL);return v;
    }
    GradientDrawable shape(int color,int radius){
        GradientDrawable d=new GradientDrawable();d.setColor(color);d.setCornerRadius(dp(radius));return d;
    }
    void pad(View v,int x,int y){v.setPadding(dp(x),dp(y),dp(x),dp(y));}
    TextView text(String s,int size,int color,boolean strong){
        TextView t=new TextView(this);t.setText(s);t.setTextSize(size);t.setTextColor(color);t.setGravity(Gravity.CENTER_VERTICAL);
        if(strong)t.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));
        return t;
    }
    void space(LinearLayout group,int n){group.addView(new Space(this),1,dp(n));}
    void flex(LinearLayout g,View v){g.addView(v,new LinearLayout.LayoutParams(0,-2,1));}
    ObjectAnimator scale(View v,float size,int duration){
        var a=ObjectAnimator.ofPropertyValuesHolder(v,PropertyValuesHolder.ofFloat(View.SCALE_X,size),
            PropertyValuesHolder.ofFloat(View.SCALE_Y,size));
        a.setDuration(duration);
        a.setInterpolator(new android.view.animation.DecelerateInterpolator());
        return a;
    }
    void feedback(View v){
        var press=new StateListAnimator();
        press.addState(new int[]{android.R.attr.state_pressed,android.R.attr.state_enabled},scale(v,.969f,85));
        press.addState(new int[0],scale(v,1f,175));
        v.setStateListAnimator(press);
        v.setForeground(new RippleDrawable(android.content.res.ColorStateList.valueOf(
            v instanceof TextView&&!(v instanceof CheckBox)?0x38ffffff:(highlight&0xffffff)|0x29000000),null,shape(Color.WHITE,22)));
    }
    void tap(View v,Runnable fn){
        v.setFocusable(true);v.setOnClickListener(view->{view.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);fn.run();});
        feedback(v);
    }
    LinearLayout group(int color){
        LinearLayout c=box(false);c.setBackground(shape(color,17));pad(c,16,5);body.addView(c);space(body,14);return c;
    }
    void section(String s){TextView t=text(s,14,highlight,true);pad(t,15,9);body.addView(t);}
    TextView row(LinearLayout parent,String title,String detail,Runnable fn){
        LinearLayout line=box(true);line.setMinimumHeight(dp(54));pad(line,0,9);
        flex(line,text(title,16,ink,true));
        TextView val=text(detail,14,muted,false);val.setGravity(Gravity.END|Gravity.CENTER_VERTICAL);val.setMaxWidth(dp(188));
        line.addView(val);
        if(fn!=null){line.addView(text("   ›",22,muted,false));tap(line,fn);}
        parent.addView(line);return val;
    }
    TextView button(String label,Runnable fn){
        TextView b=text(label,17,Color.WHITE,true);b.setGravity(Gravity.CENTER);b.setBackground(shape(accent,28));pad(b,12,15);
        tap(b,fn);return b;
    }
    void toast(String s){Toast.makeText(this,s,Toast.LENGTH_SHORT).show();}
    void copy(String s){getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("LinkNat",s));}
    @Override public void onCreate(Bundle saved){
        super.onCreate(saved);
        try{net=Network.get(this);}catch(Exception|LinkageError e){
            setContentView(text("LinkNat 无法初始化安全存储或 VPN 组件",16,Color.DKGRAY,true));return;
        }
        page=saved==null?0:saved.getInt("page",0);
        layout();
    }
    @Override protected void onSaveInstanceState(Bundle b){b.putInt("page",page);super.onSaveInstanceState(b);}
    @Override protected void onResume(){super.onResume();if(net!=null)handler.post(tick);}
    @Override protected void onPause(){handler.removeCallbacks(tick);super.onPause();}
    int mix(int a,int b,float t){
        return (int)new android.animation.ArgbEvaluator().evaluate(t,a,b);
    }
    void layout(){
        int mode=net.prefs.getInt("theme",0);
        dark=mode==2||mode==0&&(getResources().getConfiguration().uiMode&Configuration.UI_MODE_NIGHT_MASK)==Configuration.UI_MODE_NIGHT_YES;
        monet=net.prefs.getBoolean("monet",false);
        selectedAccent=net.prefs.getInt("accent",0);
        accent=!monet?0xff347afa:accentColor(selectedAccent);
        highlight=dark?mix(accent,Color.WHITE,.48f):accent;
        bg=dark?(net.prefs.getBoolean("black",true)?Color.BLACK:0xff141318):mix(Color.WHITE,accent,.055f);
        card=dark?mix(0xff212025,accent,.035f):mix(Color.WHITE,accent,.16f);
        ink=dark?0xfff6f2fa:0xff201d26;muted=dark?0xffbcb6c5:0xff696370;
        tint=dark?mix(card,accent,.38f):mix(Color.WHITE,accent,.32f);
        field=dark?0xff353239:mix(Color.WHITE,accent,.035f);
        if(!monet){
            bg=dark?0xff000000:0xfff7f7f7;
            card=dark?0xff1d1d1f:Color.WHITE;
            field=dark?0xff303033:0xfff3f4f6;
            highlight=dark?0xff74a9ff:0xff2067db;
        }
        getWindow().setDecorFitsSystemWindows(false);
        int flags=WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
        root=box(false);root.setBackgroundColor(bg);
        root.setOnApplyWindowInsetsListener((v,i)->{
            Insets p=i.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.ime()|WindowInsets.Type.displayCutout());
            v.setPadding(p.left,p.top,p.right,p.bottom);return WindowInsets.CONSUMED;
        });
        scroll=new ScrollView(this);scroll.setVerticalScrollBarEnabled(false);
        body=box(false);pad(body,12,15);scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        nav=box(true);nav.setBackground(shape(card,36));nav.setElevation(dp(4));pad(nav,4,4);
        LinearLayout.LayoutParams dock=new LinearLayout.LayoutParams(-1,-2);
        dock.setMargins(dp(18),dp(6),dp(18),dp(12));root.addView(nav,dock);
        setContentView(root);getWindow().getInsetsController().setSystemBarsAppearance(dark?0:flags,flags);
        render(page);
    }
    final String[] tabs={"首页","网络","设置"};
    void render(int index){
        int from=page;
        body.animate().cancel();
        body.setAlpha(1f);body.setTranslationX(0);
        if(index!=from&&ValueAnimator.areAnimatorsEnabled()){
            boolean nested=index>SETTINGS||from>SETTINGS;
            body.setTranslationX(dp(nested?64:18)*(index>from?1:-1));
            body.setAlpha(.15f);
            body.animate().translationX(0).alpha(1f).setDuration(nested?275:175)
                .setInterpolator(new android.view.animation.PathInterpolator(.18f,.78f,.22f,1)).start();
        }
        page=index;body.removeAllViews();nav.removeAllViews();scroll.scrollTo(0,0);
        boolean detail=index==THEME||index==ABOUT;
        nav.setVisibility(detail?View.GONE:View.VISIBLE);
        if(detail!=backRegistered){
            if(detail)getOnBackInvokedDispatcher().registerOnBackInvokedCallback(android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT,back);
            else getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback(back);
            backRegistered=detail;
        }
        if(detail){
            View arrow=chevron(true);arrow.setContentDescription("返回设置");
            tap(arrow,()->render(SETTINGS));body.addView(arrow,dp(48),dp(48));
            TextView heading=text(index==THEME?"主题设置":"关于",30,ink,true);
            pad(heading,12,12);body.addView(heading);
            if(index==THEME)themeSettings();else about();
            return;
        }
        for(int i=0;i<3;i++){
            final int n=i;boolean chosen=i==page;int color=chosen?highlight:muted;
            LinearLayout item=box(false);item.setGravity(Gravity.CENTER);pad(item,0,5);
            View icon=new View(this){
                protected void onDraw(Canvas c){
                    Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);p.setStyle(Paint.Style.STROKE);
                    p.setColor(color);p.setStrokeWidth(2);p.setStrokeCap(Paint.Cap.ROUND);p.setStrokeJoin(Paint.Join.ROUND);
                    c.scale(getWidth()/24f,getHeight()/24f);
                    if(n==0){
                        Path path=new Path();path.moveTo(3,10);path.lineTo(12,2.7f);path.lineTo(21,10);
                        path.lineTo(21,20);path.lineTo(3,20);path.close();c.drawPath(path,p);c.drawLine(10,16,14,16,p);
                    }else if(n==1){
                        c.drawCircle(12,12,9,p);c.drawOval(8,3,16,21,p);c.drawLine(3,12,21,12,p);
                    }else{
                        for(int j=0;j<3;j++){int y=5+7*j,x=j==1?16:8;c.drawLine(3,y,x-2,y,p);c.drawCircle(x,y,2,p);c.drawLine(x+2,y,21,y,p);}
                    }
                }
            };
            item.addView(icon,dp(25),dp(25));space(item,3);
            TextView label=text(tabs[i],12,color,chosen);
            label.setGravity(Gravity.CENTER);
            label.setTextAlignment(View.TEXT_ALIGNMENT_CENTER);
            item.addView(label,LinearLayout.LayoutParams.MATCH_PARENT,LinearLayout.LayoutParams.WRAP_CONTENT);
            if(chosen)item.setBackground(shape(tint,32));
            item.setSelected(chosen);
            tap(item,()->{if(!net.busy&&page!=n)render(n);});flex(nav,item);
        }
        TextView title=text(index==0?"LinkNat":tabs[index],30,ink,true);pad(title,12,18);body.addView(title);
        if(index==0)home();else if(index==1)editor();else settings();
    }
    void home(){
        LinearLayout hero=group(tint);space(hero,10);
        LinearLayout line=box(true);ImageView mark=new ImageView(this);mark.setImageResource(R.drawable.mark);
        line.addView(mark,dp(43),dp(43));LinearLayout info=box(false);info.setPadding(dp(15),0,0,0);
        state=text("",22,ink,true);info.addView(state);space(info,4);
        info.addView(text(net.mode()+"  ·  "+(net.creating()?"创建网络":net.hosted()?"邀请码":"手动地址"),14,muted,false));
        flex(line,info);hero.addView(line);space(hero,22);
        action=button("",this::toggle);hero.addView(action);space(hero,8);
        notice=text("",14,dark?0xffffb670:0xff954500,false);pad(notice,8,8);body.addView(notice);
        LinearLayout details=group(card);
        row(details,"设备名称",net.device(),null);
        localIp=row(details,"虚拟地址","",()->{if(!net.address.isEmpty()){copy(net.address);toast("已复制");}});
        if(net.creating()){
            row(details,"监听端口",net.port(),null);
            remote=row(details,"本机地址","",()->{
                if(!net.localEndpoint.isEmpty()){copy(net.localEndpoint);toast("已复制本机地址");}
            });
        }else remote=row(details,net.hosted()?"同步服务器":"节点地址","",null);
        if(!net.creating()&&!net.hosted()&&net.mode().equals("UDP+TCP")&&!net.prefs.getString("secondary","").isEmpty())
            row(details,"UDP 地址",net.prefs.getString("secondary",""),null);
        row(details,"路由范围","10.78.0.0/24",null);
        stats=text("",14,muted,false);pad(stats,0,10);details.addView(stats);
        members=group(card);displayed=null;
        LinearLayout local=group(card);
        row(local,"网络配置","",()->render(1));update();
    }
    void update(){
        if(page!=0||state==null)return;
        boolean waiting=net.busy||net.starting||net.stopping;
        state.setText(net.stopping?"正在断开":waiting?"处理中…":net.up?(net.address.isEmpty()?"分配地址中":net.members>0?"已连接":"等待成员"):"未连接");
        action.setText(net.stopping?"正在断开…":net.creating()?(net.up?"停止网络":"启动网络"):net.up?"断开连接":net.configured()?"连接网络":"配置网络");
        action.setEnabled(!waiting);action.setAlpha(waiting?.55f:1f);
        localIp.setText(net.address.isEmpty()?"未分配":net.address);
        String target=net.creating()?net.localEndpoint:net.endpoint();
        remote.setText(target.isEmpty()?"—":target);
        String message=net.issue.isEmpty()&&net.up&&net.members==0&&!waiting?net.waitingReason:net.issue;
        notice.setText(message);
        notice.setVisibility(message.isEmpty()?View.GONE:View.VISIBLE);
        stats.setVisibility(net.up?View.VISIBLE:View.GONE);
        stats.setText(net.summary);
        var online=net.online;
        if(!online.equals(displayed)){
            displayed=online;members.removeAllViews();
            members.setVisibility(online.isEmpty()?View.GONE:View.VISIBLE);
            online.forEach((ip,name)->{
                row(members,name,ip,()->{copy(ip);toast("已复制虚拟地址");});
            });
            speedState=row(members,"带宽测试","",null);
        }
        var speed=net.speed;
        speedState.setText(speed==null?"正在准备":speed.status());
    }
    interface Job {void run() throws Exception;}
    void submit(Job job){submit(job,false);}
    void submit(Job job,boolean startAfterSave){
        if(net.busy)return;net.busy=true;update();
        net.worker.execute(()->{
            String msg="";
            try{job.run();}catch(Exception e){msg=e instanceof IOException&&e.getMessage()!=null?e.getMessage():"操作失败，请检查密钥、网络配置和 VPN 授权";}
            net.busy=false;net.issue=msg;
            runOnUiThread(()->{if(!isDestroyed()&&!isFinishing()){
                if(net.issue.isEmpty()){render(0);if(startAfterSave)toggle();}
                else{toast(net.issue);update();}
            }});
        });
    }
    void toggle(){
        if(net.stopping||net.starting||net.busy)return;
        if(net.up){net.disconnect();update();return;}
        if(!net.configured()){render(1);return;}
        Intent i=VpnService.prepare(this);if(i!=null)startActivityForResult(i,8);else submit(net::connect);
    }
    @Override protected void onActivityResult(int req,int result,Intent data){
        super.onActivityResult(req,result,data);
        if(req==8){if(result==RESULT_OK)submit(net::connect);else toast("未获得 VPN 授权");}
    }
    EditText input(LinearLayout g,String label,String key,String hint,int type){
        TextView name=text(label,14,muted,false);pad(name,0,9);g.addView(name);
        EditText e=new EditText(this);e.setSingleLine();e.setInputType(type);e.setTextSize(16);e.setTextColor(ink);e.setHintTextColor(muted);
        e.setBackground(shape(field,14));pad(e,13,13);e.setHint(hint);e.setText(net.prefs.getString(key,""));
        e.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);e.setSaveEnabled(false);g.addView(e);space(g,7);return e;
    }
    void editor(){
        if(net.up||net.starting||net.stopping){row(group(card),"网络运行中","返回首页",()->render(0));return;}
        LinearLayout roles=box(true);body.addView(roles);space(body,14);
        TextView join=button("加入网络",()->{}),create=button("创建网络",()->{});
        flex(roles,join);roles.addView(new Space(this),dp(8),1);flex(roles,create);
        create.setSelected(net.creating());
        int plain=InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS;
        EditText device=input(group(card),"设备名称","device","其他成员看到的名称",plain);
        device.setText(net.device());
        device.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(32)});
        LinearLayout modes=group(card);
        String[] options={"UDP+TCP","TCP","UDP"};
        TextView selected=row(modes,"传输协议",net.mode(),null);
        LinearLayout buttons=box(true);modes.addView(buttons);space(modes,10);
        LinearLayout g=group(card);
        boolean invited=net.prefs.getBoolean("hosted",true);
        CheckBox sync=switchRow(g,"使用邀请码加入",invited);
        LinearLayout auto=box(false),manual=box(false);g.addView(auto);g.addView(manual);
        EditText host=input(auto,"同步服务器域名","directory","输入域名",plain);
        int secret=InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD;
        EditText code=input(auto,"邀请码","blank",net.prefs.contains("credential2")&&invited?"留空保留原邀请码":"输入邀请码",secret);
        LinearLayout tcp=box(false);manual.addView(tcp);
        EditText ip=input(tcp,"TCP 地址","primary","IPv4 或域名:端口",plain);
        LinearLayout extra=box(false);manual.addView(extra);
        EditText udp=input(extra,"UDP 地址","secondary","留空使用相同地址和端口",plain);
        if(net.mode().equals("UDP"))udp.setText(net.udpEndpoint());
        EditText password=input(manual,"网络密码","blank",net.prefs.contains("credential2")&&!invited?"留空保留原密码":"输入网络密码",secret);
        LinearLayout room=box(false);g.addView(room);
        EditText port=input(room,"本地监听端口","port","31880",InputType.TYPE_CLASS_NUMBER);
        port.setText(net.port());
        EditText roomPass=input(room,"网络密码","blank",net.prefs.contains("roomCredential")?"留空保留开房密码":"设置网络密码",secret);
        TextView save=button("",()->{
            boolean creating=create.isSelected(),enabled=sync.isChecked();
            String h=value(host),addr=value(ip),second=value(udp),mode=selected.getText().toString(),p=value(port);
            String pass=(creating?roomPass:enabled?code:password).getText().toString();
            String name=value(device);
            if(!creating&&!enabled&&mode.equals("UDP")&&second.isEmpty()){toast("请填写 UDP 地址");return;}
            submit(()->net.save(creating,enabled,h,addr,second,mode,pass,p,name),creating);
        });
        body.addView(save);
        Runnable change=()->{
            boolean creating=create.isSelected();
            join.setSelected(!creating);
            for(TextView b:new TextView[]{join,create}){
                b.setTextColor(b.isSelected()?Color.WHITE:ink);
                b.setBackground(shape(b.isSelected()?accent:card,28));
            }
            save.setText(creating?"创建并启动":"保存配置");
            room.setVisibility(creating?View.VISIBLE:View.GONE);
            sync.setVisibility(creating?View.GONE:View.VISIBLE);
            auto.setVisibility(!creating&&sync.isChecked()?View.VISIBLE:View.GONE);
            manual.setVisibility(!creating&&!sync.isChecked()?View.VISIBLE:View.GONE);
            boolean onlyUdp=selected.getText().equals("UDP");
            tcp.setVisibility(onlyUdp?View.GONE:View.VISIBLE);
            extra.setVisibility(selected.getText().equals("TCP")?View.GONE:View.VISIBLE);
            udp.setHint(onlyUdp?"IPv4 或域名:端口":"留空使用相同地址和端口");
            for(int i=0;i<buttons.getChildCount();i++){
                TextView b=(TextView)buttons.getChildAt(i);
                boolean on=b.getText().equals(selected.getText());b.setTextColor(on?Color.WHITE:ink);
                b.setBackground(shape(on?accent:field,24));b.setSelected(on);
            }
        };
        for(String option:options){
            TextView b=text(option,13,ink,true);b.setGravity(Gravity.CENTER);b.setMinHeight(dp(48));
            tap(b,()->{
                if(option.equals("UDP")&&value(udp).isEmpty())udp.setText(value(ip));
                selected.setText(option);change.run();
            });
            var lp=new LinearLayout.LayoutParams(0,-2,1);lp.setMargins(dp(2),0,dp(2),0);buttons.addView(b,lp);
        }
        tap(join,()->{create.setSelected(false);change.run();});
        tap(create,()->{create.setSelected(true);change.run();});
        sync.setOnCheckedChangeListener((v,on)->change.run());change.run();
    }
    String value(EditText e){return e.getText().toString().trim();}
    CheckBox switchRow(LinearLayout group,String title,boolean on){
        CheckBox toggle=new CheckBox(this){
            final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
            float progress=on?1f:0f;
            ValueAnimator slide;
            @Override public void setChecked(boolean value){
                boolean animate=isLaidOut()&&isChecked()!=value&&ValueAnimator.areAnimatorsEnabled();
                if(slide!=null)slide.cancel();
                if(animate){
                    performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK);
                    slide=ValueAnimator.ofFloat(progress,value?1f:0f);
                    slide.setDuration(170);
                    slide.addUpdateListener(a->{progress=(float)a.getAnimatedValue();invalidate();});
                    slide.start();
                }else progress=value?1f:0f;
                super.setChecked(value);
            }
            @Override public CharSequence getAccessibilityClassName(){return "android.widget.Switch";}
            @Override protected void onDraw(Canvas c){
                super.onDraw(c);
                float x=getWidth()-dp(46),y=getHeight()/2f;
                paint.setColor(mix(dark?0xff45424c:monet?mix(card,accent,.18f):0xffe6e6e6,accent,progress));
                c.drawRoundRect(x,y-dp(13),getWidth(),y+dp(13),dp(13),dp(13),paint);
                paint.setColor(isChecked()||!monet?Color.WHITE:muted);
                c.drawCircle(x+dp(13)+dp(20)*progress,y,dp(9),paint);
            }
        };
        toggle.setButtonDrawable((Drawable)null);toggle.setBackground(null);
        toggle.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);toggle.setMinHeight(dp(56));
        toggle.setPadding(0,dp(8),dp(58),dp(8));toggle.setText(title);toggle.setTextSize(16);
        toggle.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));toggle.setTextColor(ink);
        toggle.setChecked(on);toggle.setSaveEnabled(false);
        feedback(toggle);
        group.addView(toggle);return toggle;
    }
    void restyle(SharedPreferences.Editor edit){
        int y=scroll.getScrollY();edit.apply();
        var source=body;
        source.postDelayed(()->{
            if(isDestroyed()||source!=body)return;
            if(page!=THEME){layout();return;}
            layout();scroll.post(()->scroll.scrollTo(0,y));
        },ValueAnimator.areAnimatorsEnabled()?175:0);
    }
    void preview(LinearLayout pair,boolean night){
        LinearLayout option=box(false);
        View sample=new View(this){
            final Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
            @Override protected void onMeasure(int w,int h){
                int side=MeasureSpec.getSize(w);
                setMeasuredDimension(side,Math.min(side,dp(195)));
            }
            @Override protected void onDraw(Canvas c){
                float w=getWidth(),h=getHeight(),r=dp(21),inset=dp(5);
                RectF rect=new RectF(inset,inset,w-inset,h-inset);
                p.setColor(night?Color.BLACK:mix(Color.WHITE,accent,.04f));
                if(!monet)p.setShader(new LinearGradient(0,0,0,h,0xff436bfa,0xff54bafa,Shader.TileMode.CLAMP));
                c.drawRoundRect(rect,r,r,p);
                p.setShader(null);
                if(night==dark){
                    rect.inset(-dp(3),-dp(3));p.setColor(highlight);p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(dp(2));
                    c.drawRoundRect(rect,r+dp(2),r+dp(2),p);p.setStyle(Paint.Style.FILL);
                }
                for(int i=0;i<2;i++){
                    float y=h*(.21f+i*.295f);
                    p.setColor(night?(i==0?mix(0xff37343b,accent,.42f):0xff27252b):mix(Color.WHITE,accent,i==0?.36f:.15f));
                    if(!monet)p.setColor(night?0x45000000:0x36ffffff);
                    c.drawRoundRect(w*.10f,y,w*.90f,y+h*.25f,h*.06f,h*.06f,p);
                    p.setColor(!monet?(night?0x99ffffff:0x66022c75):night?0xfff1ebf8:i==0?mix(0xff201d26,accent,.35f):0xff201d26);
                    for(int j=0;j<2;j++){
                        float top=y+h*(.075f+j*.07f);
                        c.drawRoundRect(w*.19f,top,w*(j==0?.81f:.61f),top+h*.034f,h*.018f,h*.018f,p);
                    }
                }
            }
        };
        option.addView(sample,-1,-2);
        TextView name=text(night?"深色":"浅色",14,night==dark?highlight:muted,true);
        name.setGravity(Gravity.CENTER);pad(name,0,7);option.addView(name);
        option.setSelected(night==dark);
        tap(option,()->restyle(net.prefs.edit().putInt("theme",night?2:1)));
        flex(pair,option);
    }
    int accentColor(int index){
        return index==palette.length?getColor(android.R.color.system_accent1_600):palette[index];
    }
    String accentName(int index){return index==palette.length?"系统取色":colors[index];}
    void accentMenu(View anchor){
        LinearLayout choices=box(false);pad(choices,5,6);
        ScrollView list=new ScrollView(this);list.addView(choices);
        int width=Math.min(dp(196),anchor.getWidth());
        menu=new PopupWindow(list,width,-2,true);
        menu.setBackgroundDrawable(shape(card,23));menu.setElevation(dp(12));menu.setOutsideTouchable(true);
        menu.setEnterTransition(new android.transition.Fade().setDuration(155));
        menu.setExitTransition(new android.transition.Fade().setDuration(110));
        list.setClipToOutline(true);list.setBackground(shape(card,23));
        int selected=selectedAccent;
        for(int i=0;i<=colors.length;i++){
            int n=i;
            LinearLayout entry=box(true);pad(entry,13,8);entry.setMinimumHeight(dp(48));
            View swatch=new View(this);swatch.setBackground(shape(accentColor(i),9));entry.addView(swatch,dp(16),dp(16));
            TextView label=text(accentName(i),16,i==selected?highlight:ink,true);pad(label,10,0);flex(entry,label);
            if(i==selected)entry.addView(text("✓",18,highlight,true));
            tap(entry,()->{menu.dismiss();restyle(net.prefs.edit().putInt("accent",n));});
            choices.addView(entry);
        }
        list.measure(View.MeasureSpec.makeMeasureSpec(width,View.MeasureSpec.EXACTLY),View.MeasureSpec.UNSPECIFIED);
        menu.setHeight(Math.min(list.getMeasuredHeight(),menu.getMaxAvailableHeight(anchor)));
        anchor.setBackground(shape(dark?0x18ffffff:0x10000000,12));
        menu.setOnDismissListener(()->anchor.setBackground(null));
        menu.showAsDropDown(anchor,0,0,Gravity.END);
    }
    @Override protected void onDestroy(){
        if(menu!=null)menu.dismiss();
        if(backRegistered)getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback(back);
        super.onDestroy();
    }
    View chevron(boolean left){
        return new View(this){
            final Paint pen=new Paint(Paint.ANTI_ALIAS_FLAG);
            @Override protected void onDraw(Canvas c){
                pen.setColor(left?ink:muted);pen.setStrokeWidth(dp(left?2:1));pen.setStrokeCap(Paint.Cap.ROUND);
                float x=getWidth()/2f,y=getHeight()/2f,d=dp(left?8:6),dir=left?-1:1;
                c.drawLine(x-dir*d/2,y-d,x+dir*d/2,y,pen);
                c.drawLine(x-dir*d/2,y+d,x+dir*d/2,y,pen);
            }
        };
    }
    void settingsEntry(String title,String summary,int target){
        LinearLayout entry=group(card);entry.setOrientation(LinearLayout.HORIZONTAL);
        pad(entry,16,13);entry.setMinimumHeight(dp(72));
        LinearLayout labels=box(false);labels.addView(text(title,17,ink,true));space(labels,2);
        labels.addView(text(summary,14,muted,false));flex(entry,labels);
        entry.addView(chevron(false),dp(16),dp(24));tap(entry,()->render(target));
    }
    void settings(){
        String mode=net.prefs.getInt("theme",0)==0?"跟随系统":dark?"深色":"浅色";
        settingsEntry("主题设置",mode+" · "+(monet?accentName(selectedAccent):"默认蓝"),THEME);
        settingsEntry("关于","LinkNat 与开源许可",ABOUT);
        section("应用信息");
        appInfo();
    }
    void themeSettings(){
        LinearLayout pair=box(true);preview(pair,false);pair.addView(new Space(this),dp(6),1);preview(pair,true);
        body.addView(pair);space(body,10);
        LinearLayout ui=group(card);
        switchRow(ui,"跟随系统",net.prefs.getInt("theme",0)==0).setOnCheckedChangeListener((v,on)->
            restyle(net.prefs.edit().putInt("theme",on?0:dark?2:1)));
        switchRow(ui,"启用 Monet 颜色",monet).setOnCheckedChangeListener((v,on)->
            restyle(net.prefs.edit().putBoolean("monet",on)));
        if(monet)monetSettings(ui);
    }
    void monetSettings(LinearLayout ui){
        LinearLayout line=box(true);line.setMinimumHeight(dp(56));flex(line,text("强调色",16,ink,true));
        line.addView(text(accentName(selectedAccent),14,muted,true));
        View arrows=new View(this){
            @Override protected void onDraw(Canvas c){
                Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);p.setColor(muted);p.setStrokeWidth(dp(1));p.setStrokeCap(Paint.Cap.ROUND);
                for(int sign:new int[]{-1,1})for(int side:new int[]{-1,1})
                    c.drawLine(dp(16+side*4),dp(12+sign*3),dp(16),dp(12+sign*7),p);
            }
        };
        line.addView(arrows,dp(22),dp(24));tap(line,()->accentMenu(line));ui.addView(line);
        switchRow(ui,"深色模式使用纯黑背景",net.prefs.getBoolean("black",true)).setOnCheckedChangeListener((v,on)->
            restyle(net.prefs.edit().putBoolean("black",on)));
    }
    LinearLayout appInfo(){
        LinearLayout about=group(card);
        String version;
        try{version=getPackageManager().getPackageInfo(getPackageName(),0).versionName;}
        catch(android.content.pm.PackageManager.NameNotFoundException e){version="—";}
        row(about,"LinkNat 版本",version,null);row(about,"隧道协议","EasyTier · IPv4",null);
        return about;
    }
    void about(){
        LinearLayout brand=box(false);brand.setGravity(Gravity.CENTER);pad(brand,0,24);
        ImageView logo=new ImageView(this);logo.setImageResource(R.drawable.mark);
        brand.addView(logo,dp(72),dp(72));space(brand,10);
        brand.addView(text("LinkNat",24,ink,true),-2,-2);body.addView(brand);
        LinearLayout about=appInfo();
        row(about,"开源许可","",()->{
            try(var stream=getAssets().open("LICENSE.txt")){
                var view=new ScrollView(this);TextView license=text("EasyTier 2.7.1 · LGPL-3.0\nhttps://github.com/EasyTier/EasyTier/tree/v2.7.1\nJNI: qingkong9579/easytier-miuix @ d76cba0\n\n"+new String(stream.readAllBytes(),StandardCharsets.UTF_8),13,Color.DKGRAY,false);
                pad(license,16,10);view.addView(license);new AlertDialog.Builder(this,android.R.style.Theme_Material_Light_Dialog_Alert).setView(view).setPositiveButton("关闭",null).show();
            }catch(IOException ex){toast("无法读取许可");}
        });
    }
}
