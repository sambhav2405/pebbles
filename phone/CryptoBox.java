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
        return prefs(ctx).getBoolean(KEY_GLOBAL_AUTO, true);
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

    static synchronized boolean queueIfNew(Context ctx, String source, String text) {
        String clean = text == null ? "" : text.trim();
        if (clean.length() < 55) return false;
        String hash = sha256(source + "\n" + clean.replaceAll("\\s+", " "));
        SharedPreferences p = prefs(ctx);
        String raw = p.getString(KEY_HASHES, "");
        List<String> ring = raw.isEmpty() ? new ArrayList<>() : new ArrayList<>(Arrays.asList(raw.split(",")));
        if (ring.contains(hash)) return false;
        try {
            if (clean.length() <= CHUNK_LIMIT) {
                queue(ctx, source, clean);
            } else {
                int parts = (clean.length() + CHUNK_LIMIT - 1) / CHUNK_LIMIT;
                for (int idx = 0; idx < parts; idx++) {
                    int start = idx * CHUNK_LIMIT;
                    int end = Math.min(clean.length(), start + CHUNK_LIMIT);
                    String prefix = parts > 1 ? "[Part " + (idx + 1) + "/" + parts + "]\n" : "";
                    queue(ctx, source, prefix + clean.substring(start, end));
                }
            }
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

    private static PublicKey loadReceiverKey() throws Exception {
        KeyStore ks = KeyStore.getInstance("AndroidKeyStore");
        ks.load(null);
        String alias = "pebbles_local_queue_v1";
        if (!ks.containsAlias(alias)) {
            KeyPairGenerator kpg = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, "AndroidKeyStore");
            kpg.initialize(new KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_SHA512)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_RSA_OAEP)
                    .setKeySize(2048)
                    .build());
            kpg.generateKeyPair();
        }
        return ks.getCertificate(alias).getPublicKey();
    }

    static void queue(Context ctx, String source, String text) throws Exception {
        PublicKey pub;
        try (InputStream in = ctx.getAssets().open("receiver.der")) {
            byte[] der = new byte[in.available()];
            new DataInputStream(in).readFully(der);
            pub = KeyFactory.getInstance("RSA").generatePublic(new X509EncodedKeySpec(der));
        } catch (FileNotFoundException missing) {
            pub = loadReceiverKey();
        }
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
