package app.pebbles.usbinbox;

import android.accessibilityservice.AccessibilityService;
import android.graphics.Rect;
import android.os.Handler;
import android.os.Looper;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Reads the text of the AI chat that is open, and nothing else. It wakes only inside the AI apps that are switched on,
 * takes the app's name from the window that is really shown, skips start pages and lists of old chats, and keeps who wrote
 * each line. Several looks at one chat become one encrypted packet; Pebbles on the PC joins the packets to one chat.
 */
public final class AutoCaptureService extends AccessibilityService {
    private static final long SAMPLE_SCROLL_MS = 650L;
    private static final long SAMPLE_CONTENT_MS = 1400L;
    private static final long FLUSH_IDLE_MS = 8000L;
    private static final int MAX_LINES = 1500;

    private static WeakReference<AutoCaptureService> activeRef;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final List<ScreenText.Line> thread = new ArrayList<>();
    private String source = "";

    private final Runnable sampleTask = this::sampleScreen;
    private final Runnable flushTask = this::flushBuffer;

    static void flushIfActive() {
        AutoCaptureService svc = activeRef != null ? activeRef.get() : null;
        if (svc != null) svc.handler.post(svc::flushBuffer);
    }

    public void onServiceConnected() {
        super.onServiceConnected();
        activeRef = new WeakReference<>(this);
    }

    public void onAccessibilityEvent(AccessibilityEvent event) {
        if (event == null || event.getPackageName() == null || !CryptoBox.isGlobalAutoEnabled(this)) return;
        String from = mapSource(event.getPackageName().toString());
        if (from == null || !CryptoBox.isAppEnabled(this, from)) return;
        handler.removeCallbacks(sampleTask);
        handler.postDelayed(sampleTask, event.getEventType() == AccessibilityEvent.TYPE_VIEW_SCROLLED ? SAMPLE_SCROLL_MS : SAMPLE_CONTENT_MS);
        handler.removeCallbacks(flushTask);
        handler.postDelayed(flushTask, FLUSH_IDLE_MS);
    }

    public void onInterrupt() { flushBuffer(); }

    public void onDestroy() {
        flushBuffer();
        if (activeRef != null && activeRef.get() == this) activeRef = null;
        super.onDestroy();
    }

    private static final class Look {
        final List<ScreenText.Line> lines = new ArrayList<>();
        int budget = 700, width, height;
        String pkg = "";
        boolean cue, start;
    }

    private void sampleScreen() {
        if (!CryptoBox.isGlobalAutoEnabled(this)) return;
        AccessibilityNodeInfo root = getRootInActiveWindow();
        if (root == null) return;
        try {
            // the event may come from an app in the background, so only the window in front counts
            Look look = new Look();
            look.pkg = root.getPackageName() == null ? "" : root.getPackageName().toString();
            String now = mapSource(look.pkg);
            if (now == null || !CryptoBox.isAppEnabled(this, now)) return;
            look.width = getResources().getDisplayMetrics().widthPixels;
            look.height = getResources().getDisplayMetrics().heightPixels;
            look.cue = !needsCue(look.pkg);
            collect(root, look, 0);
            if (!look.cue || !ScreenText.isChat(look.lines, look.start)) return;
            if (!source.equals(now) || thread.size() > MAX_LINES) flushBuffer();
            source = now;
            if (!ScreenText.merge(thread, look.lines)) {
                flushBuffer();
                source = now;
                thread.addAll(look.lines);
            }
        } finally {
            try { root.recycle(); } catch (Exception ignored) {}
        }
        // the packet goes out when the chat has been still for a while
        handler.removeCallbacks(flushTask);
        handler.postDelayed(flushTask, FLUSH_IDLE_MS);
    }

    private void flushBuffer() {
        handler.removeCallbacks(sampleTask);
        handler.removeCallbacks(flushTask);
        if (!source.isEmpty() && !thread.isEmpty()) CryptoBox.queueChat(this, source, thread);
        thread.clear();
        source = "";
    }

    private static void collect(AccessibilityNodeInfo node, Look look, int depth) {
        if (node == null || look.budget <= 0 || depth > 40) return;
        look.budget--;
        if (node.isVisibleToUser()) {
            String cls = node.getClassName() == null ? "" : node.getClassName().toString();
            String id = node.getViewIdResourceName() == null ? "" : node.getViewIdResourceName();
            String text = node.getText() == null ? "" : node.getText().toString().trim();
            String desc = node.getContentDescription() == null ? "" : node.getContentDescription().toString().trim();
            boolean input = node.isEditable() || cls.endsWith("EditText");
            Rect r = new Rect();
            node.getBoundsInScreen(r);
            if (!look.cue) look.cue = isCue(look, id, text, desc, input, r);
            if (!input && !cls.endsWith("Button") && node.getChildCount() == 0 && text.isEmpty() && desc.length() >= 40) text = desc;
            if (!input && !text.isEmpty()) {
                if (ScreenText.isStart(text)) look.start = true;
                else if (!cls.endsWith("Button") && !ScreenText.isApp(text)) look.lines.add(new ScreenText.Line(text, ScreenText.who(r.left, r.right, look.width)));
            }
        }
        int n = Math.min(node.getChildCount(), 200);
        for (int i = 0; i < n; i++) {
            AccessibilityNodeInfo child = node.getChild(i);
            if (child == null) continue;
            try {
                collect(child, look, depth + 1);
            } finally {
                try { child.recycle(); } catch (Exception ignored) {}
            }
        }
    }

    /** These apps show much more than an AI chat, so the AI chat has to be recognised first. */
    private static boolean needsCue(String pkg) {
        return pkg.equals("com.google.android.googlequicksearchbox") || pkg.equals("com.microsoft.bing") || pkg.startsWith("com.whatsapp");
    }

    private static boolean isCue(Look look, String id, String text, String desc, boolean input, Rect r) {
        String t = text.toLowerCase(Locale.ROOT), d = desc.toLowerCase(Locale.ROOT);
        boolean top = r.bottom > 0 && r.bottom < look.height * 0.16;
        // the name above an open WhatsApp chat; the list of chats has another id, so a chat with a person is never read
        if (look.pkg.startsWith("com.whatsapp")) return id.endsWith(":id/conversation_contact_name") && t.equals("meta ai");
        String name = look.pkg.equals("com.microsoft.bing") ? "copilot" : "gemini";
        return top && (t.equals(name) || d.equals(name)) || input && (t.contains(name) || d.contains(name)) || t.equals("ask " + name) || t.equals("message " + name) || d.equals("ask " + name);
    }

    private static String mapSource(String pkg) {
        switch (pkg) {
            case "com.openai.chatgpt": return "ChatGPT";
            case "com.anthropic.claude": return "Claude";
            case "com.google.android.apps.bard":
            case "com.google.android.googlequicksearchbox": return "Gemini";
            case "ai.perplexity.app.android": return "Perplexity";
            case "com.microsoft.bing":
            case "com.microsoft.copilot": return "Copilot";
            case "ai.x.grok":
            case "com.x.grok": return "Grok";
            case "com.whatsapp":
            case "com.whatsapp.w4b": return "Meta AI";
            default: return null;
        }
    }
}
