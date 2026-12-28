package app.pebbles.usbinbox;
import android.app.Activity;
import android.os.Bundle;
import android.content.Intent;
import android.widget.*;
import android.view.*;
import android.graphics.Color;
import java.io.*;
import java.util.UUID;
import java.security.*;
import java.security.spec.*;
import javax.crypto.*;
import javax.crypto.spec.*;
import org.json.JSONObject;
import java.nio.charset.StandardCharsets;

public final class Inbox extends Activity {
    private int px(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    private TextView label(String text,int size,int color){
        TextView v=new TextView(this); v.setText(text); v.setTextSize(size); v.setTextColor(color);
        v.setPadding(0,px(10),0,px(8));return v;
    }
    public void onCreate(Bundle state){
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        ScrollView scroll=new ScrollView(this);
        LinearLayout box=new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(px(22),px(50),px(22),px(50));
        scroll.setBackgroundColor(0xfff3f7f6);
        scroll.addView(box); setContentView(scroll);
        box.addView(label("PEBBLES   /   USB",14,0xff006d5a));
        // A fixed, non-user receipt tests Android encryption and USB pairing once.
        try {
            if(!getPreferences(0).getBoolean("tested",false)) {
                queue("PairCheck","PairCheck");
                getPreferences(0).edit().putBoolean("tested",true).apply();
            }
        } catch(Exception ignored) {
            box.addView(label("Pairing check failed. Reopen after unlocking your device.",14,0xff993333));
        }
        box.addView(label("Save a conversation",26,0xff102f30));
        box.addView(label("No internet permission. Only the text you confirm goes to your paired PC. A shared link alone cannot import a private chat.",15,0xff365858));
        Spinner source=new Spinner(this);
        source.setAdapter(new ArrayAdapter<String>(this,android.R.layout.simple_spinner_dropdown_item,
            new String[]{"Other","ChatGPT","Claude","Gemini","Antigravity","Perplexity","Browser"}));
        box.addView(source);
        EditText input=new EditText(this);input.setMinLines(5);input.setMaxLines(12);
        input.setHint("Paste text, or select text in another app and share to Pebbles USB");
        input.setGravity(Gravity.TOP);input.setSaveEnabled(false);
        CharSequence shared=getIntent().getCharSequenceExtra(Intent.EXTRA_TEXT);
        if(shared==null)shared=getIntent().getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT);
        if(shared!=null)input.setText(shared);
        box.addView(input);
        Button save=new Button(this); save.setText("Encrypt & queue");save.setTextColor(Color.WHITE);
        save.setBackgroundColor(0xff006d5a);box.addView(save);
        TextView info=label("Connect by USB after signing in to Windows. The conversation is marked Personal in Pebbles.",15,0xff365858);box.addView(info);
        save.setOnClickListener(v->{
            String s=input.getText().toString().trim();
            if(s.isEmpty()||s.length()>32000||s.matches("(?i)https?://\\S+")){
                info.setText("Select the message text, up to 32,000 characters. Links alone are skipped.");return;
            }
            try{
                queue(source.getSelectedItem().toString(),s);
                input.setText("");info.setText("Encrypted and queued. Keep USB connected until Pebbles confirms import.");
            }catch(Exception e){info.setText("Could not queue. Your text is still here. Check storage and pairing.");}
        });
    }
    void queue(String source,String text)throws Exception{
        byte[] der;
        try(InputStream in=getAssets().open("receiver.der")){der=new byte[in.available()];new DataInputStream(in).readFully(der);}
        PublicKey pub=KeyFactory.getInstance("RSA").generatePublic(new X509EncodedKeySpec(der));
        KeyGenerator gen=KeyGenerator.getInstance("AES");gen.init(256);SecretKey key=gen.generateKey();
        Cipher wrap=Cipher.getInstance("RSA/ECB/OAEPWithSHA-256AndMGF1Padding");
        wrap.init(Cipher.ENCRYPT_MODE,pub,new OAEPParameterSpec("SHA-256","MGF1",MGF1ParameterSpec.SHA256,PSource.PSpecified.DEFAULT));
        Cipher aes=Cipher.getInstance("AES/GCM/NoPadding"); aes.init(Cipher.ENCRYPT_MODE,key);
        String body=new JSONObject().put("source",source).put("text",text).put("time",System.currentTimeMillis()).toString();
        byte[] data=aes.doFinal(body.getBytes(StandardCharsets.UTF_8));
        File dir=getExternalFilesDir(null);
        if(dir==null)throw new IOException();
        String id=UUID.randomUUID().toString();
        File tmp=new File(dir,id+".tmp");
        try(FileOutputStream out=new FileOutputStream(tmp)){
            out.write(wrap.doFinal(key.getEncoded()));out.write(aes.getIV());out.write(data);
        }
        if(!tmp.renameTo(new File(dir,id+".pbu")))throw new IOException();
    }
}
