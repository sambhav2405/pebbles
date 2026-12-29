package app.pebbles.usbinbox;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.text.TextUtils;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.spec.*;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.UUID;
import javax.crypto.*;
import javax.crypto.spec.*;
import org.json.JSONObject;

final class CryptoBox {
    private static final String PREFS = "pebbles_inbox_prefs";
    private static final String KEY_HASHES = "seen_hashes";
    private static final String KEY_AUTO_COUNT = "auto_count";
    private static final String KEY_GLOBAL_AUTO = "auto_global_enabled";
    private static final String KEY_LIVE_ACTIVITY = "live_activity_enabled";
    private static final String KEY_PREFIX_APP = "auto_app_";
    private static final int MAX_HASHES = 240;
    private static final int CHUNK_LIMIT = 30000;

    static boolean isGlobalAutoEnabled(Context ctx) {
        return prefs(ctx).getBoolean(KEY_GLOBAL_AUTO, false);
    }

    static void setGlobalAutoEnabled(Context ctx, boolean on) {
        prefs(ctx).edit().putBoolean(KEY_GLOBAL_AUTO, on).apply();
    }

    static boolean isLiveActivityEnabled(Context ctx) {
        return prefs(ctx).getBoolean(KEY_LIVE_ACTIVITY, false);
    }

    static void setLiveActivityEnabled(Context ctx, boolean on) {
        prefs(ctx).edit().putBoolean(KEY_LIVE_ACTIVITY, on).apply();
    }

    static boolean isAppEnabled(Context ctx, String source) {
        return prefs(ctx).getBoolean(KEY_PREFIX_APP + source, true);
    }

    static void setAppEnabled(Context ctx, String source, boolean on) {
        prefs(ctx).edit().putBoolean(KEY_PREFIX_APP + source, on).apply();
    }

    static int autoCount(Context ctx) {
        return prefs(ctx).getInt(KEY_AUTO_COUNT, 0);
    }

    static int queueCount(Context ctx) {
        File dir = ctx.getExternalFilesDir(null);
        int count = 0;
        if (dir != null && dir.listFiles() != null) {
            for (File f : dir.listFiles())
                if (f.getName().endsWith(".pbu")) count++;
        }
        return count;
    }

    /** One look at a chat, in packets that fit. Each packet starts with the end of the one before, so the PC can join them. */
    static synchronized boolean queueChat(Context ctx, String source, List<ScreenText.Line> lines) {
        String[] all = ScreenText.pack(lines);
        String hash = sha256(source + "\n" + all[0]);
        SharedPreferences p = prefs(ctx);
        String raw = p.getString(KEY_HASHES, "");
        List<String> ring = raw.isEmpty() ? new ArrayList<>() : new ArrayList<>(Arrays.asList(raw.split(",")));
        if (all[0].isEmpty() || ring.contains(hash)) return false;
        try {
            for (String[] part : ScreenText.split(all[0], all[1], CHUNK_LIMIT)) queue(ctx, source, part[0], part[1], "screen");
            ring.add(hash);
            if (ring.size() > MAX_HASHES) ring = ring.subList(ring.size() - MAX_HASHES, ring.size());
            p.edit()
                .putString(KEY_HASHES, TextUtils.join(",", ring))
                .putInt(KEY_AUTO_COUNT, p.getInt(KEY_AUTO_COUNT, 0) + 1)
                .apply();
            LiveStatus.sync(ctx);
            return true;
        } catch (Exception ignored) {
            return false;
        }
    }

    static void clearQueue(Context ctx) {
        File dir = ctx.getExternalFilesDir(null);
        File[] all = dir == null ? null : dir.listFiles();
        if (all != null) for (File f : all) if (f.getName().endsWith(".pbu")) f.delete();
    }

    /** Eight digits of a PC's key. Pebbles on that PC shows the same ones. */
    static String code(byte[] key) {
        try {
            long n = java.nio.ByteBuffer.wrap(java.security.MessageDigest.getInstance("SHA-256").digest(key)).getLong() & Long.MAX_VALUE;
            String s = String.format(java.util.Locale.ROOT, "%08d", n % 100000000L);
            return s.substring(0, 4) + " " + s.substring(4);
        } catch (Exception impossible) {
            throw new IllegalStateException(impossible);
        }
    }

    static PublicKey receiverKey(File file) throws Exception {
        if (!file.isFile() || file.length() < 200 || file.length() > 1024)
            throw new IOException("Connect your PC and choose Pair phone first.");
        byte[] der = new byte[(int) file.length()];
        try (DataInputStream in = new DataInputStream(new FileInputStream(file))) {
            in.readFully(der);
        }
        PublicKey key = KeyFactory.getInstance("RSA").generatePublic(new X509EncodedKeySpec(der));
        if (((java.security.interfaces.RSAPublicKey) key).getModulus().bitLength() != 3072)
            throw new GeneralSecurityException("Expected the Pebbles receiver key.");
        return key;
    }

    /** Text that was shared or pasted. */
    static void queue(Context ctx, String source, String text) throws Exception { queue(ctx, source, text, null, "share"); }

    private static void queue(Context ctx, String source, String text, String roles, String kind) throws Exception {
        PublicKey pub = receiverKey(new File(ctx.getFilesDir(), "receiver.der"));
        KeyGenerator gen = KeyGenerator.getInstance("AES");
        gen.init(256);
        SecretKey key = gen.generateKey();
        Cipher wrap = Cipher.getInstance("RSA/ECB/OAEPWithSHA-256AndMGF1Padding");
        wrap.init(Cipher.ENCRYPT_MODE, pub,
                new OAEPParameterSpec("SHA-256", "MGF1", MGF1ParameterSpec.SHA256, PSource.PSpecified.DEFAULT));
        Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
        aes.init(Cipher.ENCRYPT_MODE, key);
        String body = new JSONObject()
                .put("source", source)
                .put("text", text)
                .put("roles", roles)
                .put("kind", kind)
                .put("time", System.currentTimeMillis())
                .toString();
        byte[] data = aes.doFinal(body.getBytes(StandardCharsets.UTF_8));
        File dir = ctx.getExternalFilesDir(null);
        if (dir == null) throw new IOException("Storage unavailable");
        String id = UUID.randomUUID().toString();
        File tmp = new File(dir, id + ".tmp");
        try (FileOutputStream out = new FileOutputStream(tmp)) {
            out.write(wrap.doFinal(key.getEncoded()));
            out.write(aes.getIV());
            out.write(data);
        }
        if (!tmp.renameTo(new File(dir, id + ".pbu"))) throw new IOException("Rename failed");
    }

    private static SharedPreferences prefs(Context ctx) {
        return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    private static String sha256(String s) {
        try {
            byte[] d = MessageDigest.getInstance("SHA-256").digest(s.getBytes(StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.append(String.format("%02x", d[i] & 0xff));
            return sb.toString();
        } catch (Exception e) {
            return String.valueOf(s.hashCode());
        }
    }
}
