package app.pebbles.usbinbox;

import android.content.Intent;
import android.provider.Settings;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;

/** Quick Settings tile for 1-tap Pause/Resume of Pebbles Auto-Capture with 0 background RAM when closed. */
public final class CaptureTileService extends TileService {
    public void onStartListening() {
        super.onStartListening();
        updateTile();
    }

    public void onClick() {
        super.onClick();
        if (!isServiceOn()) {
            Intent i = new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS);
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            startActivityAndCollapse(i);
            return;
        }
        boolean next = !CryptoBox.isGlobalAutoEnabled(this);
        if (!next) AutoCaptureService.flushIfActive();
        CryptoBox.setGlobalAutoEnabled(this, next);
        updateTile();
    }

    private boolean isServiceOn() {
        try {
            String enabled = Settings.Secure.getString(getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
            return enabled != null && enabled.contains(getPackageName());
        } catch (Exception e) {
            return false;
        }
    }

    private void updateTile() {
        Tile t = getQsTile();
        if (t == null) return;
        boolean svc = isServiceOn();
        boolean armed = svc && CryptoBox.isGlobalAutoEnabled(this);
        t.setState(armed ? Tile.STATE_ACTIVE : Tile.STATE_INACTIVE);
        t.setLabel("Pebbles Auto");
        if (!svc) t.setSubtitle("Setup Needed");
        else if (armed) t.setSubtitle("On · Q:" + CryptoBox.queueCount(this));
        else t.setSubtitle("Paused");
        t.updateTile();
    }
}
