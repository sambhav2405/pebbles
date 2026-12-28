package app.pebbles.usbinbox;

import android.accessibilityservice.AccessibilityService;
import android.graphics.Rect;
import android.os.Handler;
import android.os.Looper;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/**
 * Event-driven, zero-polling, zero-network chat capture with Scroll-Accumulation Merge.
 * Wakes ONLY inside enabled AI packages (~0% idle battery/CPU). Scrolling an old chat
 * or letting a new chat finish automatically merges into one clean encrypted packet.
 */
public final class AutoCaptureService extends AccessibilityService {
    private static final long SAMPLE_SCROLL_MS = 650L;
    private static final long SAMPLE_CONTENT_MS = 1400L;
    private static final long FLUSH_IDLE_MS = 8000L;
    private static final Set<String> CHROME_STOP = new HashSet<>(Arrays.asList(
        "new chat", "ask anything", "message chatgpt", "ask gemini", "talk to claude",
        "message claude", "ask anything...", "search or ask", "temporary chat",
        "ask copilot", "ask grok", "think harder", "deepsearch",
        "ask meta ai or search", "meta ai", "today", "yesterday",
        "send", "copy", "regenerate", "share", "good response", "bad response",
        "thinking", "deep research", "model", "upgrade", "menu"
    ));

    private static WeakReference<AutoCaptureService> activeRef;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final List<String> threadBuffer = new ArrayList<>();
    private final Set<String> threadSeen = new LinkedHashSet<>();
    private String activePkg = "";
    private String activeSource = "";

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
        if (event == null || event.getPackageName() == null) return;
        if (!CryptoBox.isGlobalAutoEnabled(this)) return;
        String pkg = event.getPackageName().toString();
        String source = mapSource(pkg);

        if (!activePkg.isEmpty() && !pkg.equals(activePkg)) {
            flushBuffer();
        }
        if (source == null || !CryptoBox.isAppEnabled(this, source)) return;

        activePkg = pkg;
        activeSource = source;
        int type = event.getEventType();
        handler.removeCallbacks(sampleTask);
        handler.postDelayed(sampleTask, type == AccessibilityEvent.TYPE_VIEW_SCROLLED ? SAMPLE_SCROLL_MS : SAMPLE_CONTENT_MS);
        handler.removeCallbacks(flushTask);
        handler.postDelayed(flushTask, FLUSH_IDLE_MS);
    }

    public void onInterrupt() {
        handler.removeCallbacks(sampleTask);
        handler.removeCallbacks(flushTask);
        flushBuffer();
    }

    public void onDestroy() {
        handler.removeCallbacks(sampleTask);
        handler.removeCallbacks(flushTask);
        flushBuffer();
        if (activeRef != null && activeRef.get() == this) activeRef = null;
        super.onDestroy();
    }

    private void sampleScreen() {
        if (activeSource.isEmpty() || !CryptoBox.isGlobalAutoEnabled(this) || !CryptoBox.isAppEnabled(this, activeSource)) return;
        AccessibilityNodeInfo root = getRootInActiveWindow();
        if (root == null) return;
        try {
            List<String> frame = new ArrayList<>();
            Set<String> frameSeen = new HashSet<>();
            int mode = "com.google.android.googlequicksearchbox".equals(activePkg) ? 1
                     : ("com.whatsapp".equals(activePkg) || "com.whatsapp.w4b".equals(activePkg)) ? 2 : 0;
            boolean[] hasCue = { mode == 0 };
            int[] budget = { 220 };
            collectText(root, frame, frameSeen, hasCue, mode, budget, 0);
            if (!hasCue[0] || frame.size() < 2) return;
            mergeFrame(frame);
        } finally {
            try { root.recycle(); } catch (Exception ignored) {}
        }
    }

    private void mergeFrame(List<String> frame) {
        if (threadBuffer.isEmpty()) {
            for (String l : frame) {
                if (threadSeen.add(l)) threadBuffer.add(l);
            }
            return;
        }
        // Check overlap with current thread buffer
        int firstOverlapInFrame = -1;
        int firstOverlapInBuf = -1;
        for (int fi = 0; fi < frame.size(); fi++) {
            String line = frame.get(fi);
            if (threadSeen.contains(line)) {
                firstOverlapInFrame = fi;
                firstOverlapInBuf = threadBuffer.indexOf(line);
                break;
            }
        }

        if (firstOverlapInFrame < 0 && frame.size() >= 3) {
            // Completely different conversation screen: flush old thread and start fresh
            flushBuffer();
            for (String l : frame) {
                if (threadSeen.add(l)) threadBuffer.add(l);
            }
            return;
        }

        // Prepend lines scrolled ABOVE earliest overlap
        if (firstOverlapInBuf == 0 && firstOverlapInFrame > 0) {
            int ins = 0;
            for (int i = 0; i < firstOverlapInFrame; i++) {
                String l = frame.get(i);
                if (threadSeen.add(l)) threadBuffer.add(ins++, l);
            }
        }
        // Append any unseen lines at bottom / streamed AI reply
        for (String l : frame) {
            if (threadSeen.add(l)) threadBuffer.add(l);
        }
    }

    private void flushBuffer() {
        handler.removeCallbacks(sampleTask);
        handler.removeCallbacks(flushTask);
        if (threadBuffer.size() >= 2 && !activeSource.isEmpty()) {
            String joined = String.join("\n", threadBuffer).trim();
            if (joined.length() >= 70) {
                CryptoBox.queueIfNew(this, activeSource, joined);
            }
        }
        threadBuffer.clear();
        threadSeen.clear();
    }

    private static void collectText(AccessibilityNodeInfo node, List<String> out, Set<String> seen, boolean[] hasCue, int mode, int[] budget, int depth) {
        if (node == null || budget[0] <= 0 || depth > 26 || out.size() > 140) return;
        budget[0]--;
        if (node.isVisibleToUser()) {
            CharSequence cls = node.getClassName();
            boolean isInput = cls != null && cls.toString().endsWith("EditText");
            CharSequence txt = node.getText();
            CharSequence desc = node.getContentDescription();
            if (!hasCue[0]) {
                String tStr = txt != null ? txt.toString().trim() : "";
                if (mode == 1) {
                    String probe = (tStr + " " + (desc != null ? desc.toString() : "")).toLowerCase();
                    if (probe.contains("gemini") || probe.contains("ask gemini")) hasCue[0] = true;
                } else if (mode == 2 && !tStr.isEmpty() && tStr.length() <= 24) {
                    Rect r = new Rect();
                    node.getBoundsInScreen(r);
                    if (r.top > 0 && r.top < 360 && (tStr.equalsIgnoreCase("Meta AI") || tStr.toLowerCase().startsWith("meta ai"))) {
                        hasCue[0] = true;
                    }
                }
            }
            if (!isInput && txt != null) {
                String line = txt.toString().trim();
                String low = line.toLowerCase();
                if (line.length() >= 18 && !CHROME_STOP.contains(low) && seen.add(line)) {
                    out.add(line);
                }
            }
        }
        int n = Math.min(node.getChildCount(), 40);
        for (int i = 0; i < n; i++) {
            AccessibilityNodeInfo ch = node.getChild(i);
            if (ch == null) continue;
            try {
                collectText(ch, out, seen, hasCue, mode, budget, depth + 1);
            } finally {
                try { ch.recycle(); } catch (Exception ignored) {}
            }
        }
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
