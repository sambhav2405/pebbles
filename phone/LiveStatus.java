package app.pebbles.usbinbox;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Build;
import android.provider.Settings;

/**
 * Event-only Android Live Activity (Ongoing Status Notification).
 * Uses zero background timers or polling; updates strictly on capture/flush/toggle events.
 */
final class LiveStatus {
    private static final String CH_ID = "pebbles_live_v1";
    private static final int NOTIF_ID = 3301;
    static final String ACT_FLUSH = "app.pebbles.usbinbox.ACTION_FLUSH";
    static final String ACT_TOGGLE = "app.pebbles.usbinbox.ACTION_TOGGLE";

    public static final class ActionReceiver extends BroadcastReceiver {
        public void onReceive(Context ctx, Intent intent) {
            if (intent == null || intent.getAction() == null) return;
            String act = intent.getAction();
            if (ACT_FLUSH.equals(act)) {
                AutoCaptureService.flushIfActive();
                sync(ctx);
            } else if (ACT_TOGGLE.equals(act)) {
                boolean next = !CryptoBox.isGlobalAutoEnabled(ctx);
                if (!next) AutoCaptureService.flushIfActive();
                CryptoBox.setGlobalAutoEnabled(ctx, next);
                sync(ctx);
            }
        }
    }

    static boolean canPost(Context ctx) {
        if (Build.VERSION.SDK_INT >= 33) {
            return ctx.checkSelfPermission("android.permission.POST_NOTIFICATIONS") == PackageManager.PERMISSION_GRANTED;
        }
        return true;
    }

    static void sync(Context ctx) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return;
        if (!CryptoBox.isLiveActivityEnabled(ctx) || !canPost(ctx)) {
            nm.cancel(NOTIF_ID);
            return;
        }
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(CH_ID, "Pebbles Live Activity", NotificationManager.IMPORTANCE_LOW);
            ch.setShowBadge(false);
            ch.enableVibration(false);
            ch.setSound(null, null);
            nm.createNotificationChannel(ch);
        }

        boolean svcOn = isServiceOn(ctx);
        boolean armed = svcOn && CryptoBox.isGlobalAutoEnabled(ctx);
        int q = CryptoBox.queueCount(ctx);
        int autoN = CryptoBox.autoCount(ctx);

        String title = armed ? "Pebbles Live · Armed" : svcOn ? "Pebbles Live · Paused" : "Pebbles · Setup Needed";
        String body = autoN + " captured · " + q + " USB queued";

        Intent openIntent = new Intent(ctx, Inbox.class);
        openIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        int piFlags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        PendingIntent openPi = PendingIntent.getActivity(ctx, 1, openIntent, piFlags);

        Intent flushI = new Intent(ctx, ActionReceiver.class).setAction(ACT_FLUSH);
        PendingIntent flushPi = PendingIntent.getBroadcast(ctx, 2, flushI, piFlags);

        Intent togI = new Intent(ctx, ActionReceiver.class).setAction(ACT_TOGGLE);
        PendingIntent togPi = PendingIntent.getBroadcast(ctx, 3, togI, piFlags);

        Notification.Builder b = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(ctx, CH_ID)
                : new Notification.Builder(ctx);
        int iconRes = ctx.getApplicationInfo().icon != 0 ? ctx.getApplicationInfo().icon : android.R.drawable.stat_notify_sync;
        b.setSmallIcon(iconRes)
         .setContentTitle(title)
         .setContentText(body)
         .setContentIntent(openPi)
         .setOngoing(true)
         .setOnlyAlertOnce(true)
         .setColor(0xFF2E3A8C)
         .addAction(new Notification.Action.Builder(0, "Save Now", flushPi).build())
         .addAction(new Notification.Action.Builder(0, armed ? "Pause" : "Resume", togPi).build());

        try {
            nm.notify(NOTIF_ID, b.build());
        } catch (Exception ignored) {}
    }

    static boolean isServiceOn(Context ctx) {
        try {
            String enabled = Settings.Secure.getString(ctx.getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
            return enabled != null && enabled.contains(ctx.getPackageName());
        } catch (Exception e) {
            return false;
        }
    }
}
