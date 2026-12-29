package app.pebbles.usbinbox;

import android.animation.ArgbEvaluator;
import android.animation.LayoutTransition;
import android.animation.ObjectAnimator;
import android.animation.ValueAnimator;
import android.app.Activity;
import android.app.KeyguardManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.LayerDrawable;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.text.Editable;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.view.*;
import android.view.animation.AccelerateDecelerateInterpolator;
import android.view.animation.DecelerateInterpolator;
import android.view.animation.OvershootInterpolator;
import android.widget.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.spec.*;
import java.util.ArrayList;
import java.util.List;
import javax.crypto.*;
import javax.crypto.spec.*;
import org.json.JSONArray;
import org.json.JSONObject;

public final class Inbox extends Activity {
    private static final String KEY_ALIAS = "pebbles_phone_view_v1";
    private static final String KEY_ALIAS_SHA256 = "pebbles_phone_view_sha256_v2";
    private static final String KEY_ALIAS_SHA1 = "pebbles_phone_view_sha1_v2";
    private static final int REQ_AUTH = 4091;
    private static final int REQ_NOTIF = 4092;
    private static final int REQ_PAIR = 4093;
    private static final String[] AUTO_APPS = { "ChatGPT", "Gemini", "Claude", "Perplexity", "Copilot", "Grok",
            "Meta AI" };
    private static final String[] SOURCES = { "ChatGPT", "Claude", "Gemini", "Antigravity", "Perplexity", "Copilot",
            "Grok", "Meta AI", "Other" };

    // Light Editorial Claymorphism + Frosted Glassmorphism Palette
    private static final int C_BG = 0xFFF2F3FA; // Soft Pearl Lavender Mist
    private static final int C_GLASS = 0xD8FFFFFF; // Translucent Frosted Glass
    private static final int C_GLASS_ALT = 0xCCECEFFA; // Frosted Slate Dock
    private static final int C_CLAY_WHITE = 0xFFFFFFFF; // Tactile Clay White
    private static final int C_CLAY_SHADOW = 0xFFD5DAEC; // Soft Clay Under-Bevel
    private static final int C_PILL_BG = 0xFFE3E7FA; // Periwinkle Clay Tint
    private static final int C_ACCENT = 0xFF3341A0; // Royal Indigo Clay
    private static final int C_ACCENT_TOP = 0xFF4757BF; // Top Cushion Highlight
    private static final int C_ACCENT_DEEP = 0xFF222C73; // Clay Bottom Rim
    private static final int C_INK = 0xFF171B2E; // Deep Midnight Ink
    private static final int C_MUTED = 0xFF5E647D; // Cool Slate Muted
    private static final int C_ON_ACCENT = 0xFFFFFFFF; // Crisp White on Indigo
    private static final int C_BORDER = 0xFFD8DDF0; // Glass Rim Hairline
    private static final int C_TERRA = 0xFFCC5B33; // Warm Terracotta
    private static final int C_TERRA_TOP = 0xFFE0734B;
    private static final int C_TERRA_BG = 0xFFFDECE5;
    private static final int C_DANGER = 0xFFC02626;
    private static final int C_DANGER_BG = 0xFFFEE4E4;

    private static final class ClayToggle {
        FrameLayout track;
        View thumb;
        GradientDrawable trackBg;
        boolean state;
        int trackOnColor, trackOffColor;
    }

    private int activeTab = 0; // 0=Auto, 1=Share, 2=Laptop
    private String selectedSource = "ChatGPT";
    private boolean confirmClearQueue = false, unlockedSession = false;
    private JSONArray cachedChats = new JSONArray();
    private String currentReaderText = "";

    private final List<ClayToggle> appToggles = new ArrayList<>();
    private final List<TextView> appStateLabels = new ArrayList<>();
    private final List<TextView> sourceChips = new ArrayList<>();
    private final TextView[] navTabs = new TextView[3];
    private final AccelerateDecelerateInterpolator easeInOut = new AccelerateDecelerateInterpolator();
    private final OvershootInterpolator spring = new OvershootInterpolator(1.7f);

    private final Typeface fMed = Typeface.create("sans-serif-medium", Typeface.NORMAL);
    private final Typeface fReg = Typeface.create("sans-serif", Typeface.NORMAL);
    private final Typeface fMono = Typeface.create("monospace", Typeface.BOLD);

    private TextView queuePill, guidePill, autoBadge, autoCountText, liveDot;
    private Button pairPill;
    private String laptopSyncedAt = "";
    private ClayToggle globalSwitch, liveActivitySwitch;
    private Button autoSetupBtn, clearQueueBtn;
    private EditText inputBox, laptopSearch;
    private TextView charCount, shareStatus;
    private LinearLayout pageAuto, pageShare, pageLaptop, bottomDockWrap, navHighlight;
    private ScrollView guideOverlay;
    private LinearLayout lockCard, browsePane, laptopList, readerPane;
    private TextView laptopStatus, laptopCountStatus, emptySearchText, readerTitle, readerMeta, readerBody;
    private Button clearSearchBtn;
    private View navPillSlide;
    private ObjectAnimator pulseAnim;

    private int px(int dp) {
        return Math.round(dp * getResources().getDisplayMetrics().density);
    }

    // Soft Frosted Glass drawable with specular white border
    private Drawable glassBg(int fill, int border, int radiusDp) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(fill);
        g.setCornerRadius(px(radiusDp));
        g.setStroke(px(1), border);
        return g;
    }

    // Tactile 3D Claymorphic Drawable (soft under-shadow layer + cushioned gradient
    // body + top-rim)
    private Drawable clayBg(int topColor, int bottomColor, int shadowColor, int rimColor, int radiusDp) {
        GradientDrawable shadow = new GradientDrawable();
        shadow.setColor(shadowColor);
        shadow.setCornerRadius(px(radiusDp));

        GradientDrawable body = new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
                new int[] { topColor, bottomColor });
        body.setCornerRadius(px(radiusDp));
        if (rimColor != 0)
            body.setStroke(px(1), rimColor);

        LayerDrawable ld = new LayerDrawable(new Drawable[] { shadow, body });
        ld.setLayerInset(0, 0, px(3), 0, 0);
        ld.setLayerInset(1, 0, 0, 0, px(3));
        return ld;
    }

    private GradientDrawable circleBg(int fill, int rim) {
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.OVAL);
        d.setColor(fill);
        if (rim != 0)
            d.setStroke(px(1), rim);
        return d;
    }

    private TextView label(String text, int sp, int color, boolean medium) {
        TextView v = new TextView(this);
        v.setText(text);
        v.setTextSize(sp);
        v.setTextColor(color);
        v.setTypeface(medium ? fMed : fReg);
        return v;
    }

    private void pressBounce(View v) {
        v.animate().cancel();
        v.setScaleX(0.94f);
        v.setScaleY(0.94f);
        v.animate().scaleX(1f).scaleY(1f).setDuration(220).setInterpolator(spring).start();
    }

    private ClayToggle makeClayToggle(int onColor, int offColor, boolean initial) {
        ClayToggle tg = new ClayToggle();
        tg.state = initial;
        tg.trackOnColor = onColor;
        tg.trackOffColor = offColor;

        int w = px(52), h = px(30), pad = px(3), thumbSz = px(24);
        tg.track = new FrameLayout(this);
        tg.track.setLayoutParams(new LinearLayout.LayoutParams(w, h));
        tg.trackBg = new GradientDrawable();
        tg.trackBg.setCornerRadius(h / 2f);
        tg.trackBg.setColor(initial ? onColor : offColor);
        tg.trackBg.setStroke(px(1), initial ? 0x44FFFFFF : C_BORDER);
        tg.track.setBackground(tg.trackBg);

        tg.thumb = new View(this);
        FrameLayout.LayoutParams tlp = new FrameLayout.LayoutParams(thumbSz, thumbSz,
                Gravity.CENTER_VERTICAL | Gravity.START);
        tlp.setMargins(pad, 0, pad, 0);
        tg.thumb.setLayoutParams(tlp);
        tg.thumb.setBackground(circleBg(Color.WHITE, 0x22000000));
        tg.thumb.setElevation(px(3));
        tg.thumb.setTranslationX(initial ? (w - thumbSz - pad * 2) : 0);
        tg.track.addView(tg.thumb);
        return tg;
    }

    private void setToggleState(ClayToggle tg, boolean next, boolean animate) {
        boolean changed = tg.state != next;
        tg.state = next;
        float targetX = next ? (px(52) - px(24) - px(6)) : 0f;
        int targetColor = next ? tg.trackOnColor : tg.trackOffColor;
        if (!animate) {
            tg.thumb.setTranslationX(targetX);
            tg.trackBg.setColor(targetColor);
            tg.trackBg.setStroke(px(1), next ? 0x44FFFFFF : C_BORDER);
            return;
        }
        tg.thumb.animate().translationX(targetX).setDuration(220).setInterpolator(easeInOut).start();
        if (changed) {
            ValueAnimator colorAnim = ValueAnimator.ofObject(new ArgbEvaluator(),
                    next ? tg.trackOffColor : tg.trackOnColor, targetColor);
            colorAnim.setDuration(220);
            colorAnim.setInterpolator(easeInOut);
            colorAnim.addUpdateListener(a -> tg.trackBg.setColor((int) a.getAnimatedValue()));
            colorAnim.start();
            pressBounce(tg.track);
        }
        tg.trackBg.setStroke(px(1), next ? 0x44FFFFFF : C_BORDER);
    }

    // Soft pastel ambient background canvas so translucent Glassmorphism pops
    // visually
    private final class AmbientRoot extends LinearLayout {
        private final Paint glow = new Paint(Paint.ANTI_ALIAS_FLAG);

        AmbientRoot(Context ctx) {
            super(ctx);
            setWillNotDraw(false);
        }

        protected void onDraw(Canvas canvas) {
            super.onDraw(canvas);
            int w = getWidth(), h = getHeight();
            glow.setColor(0x55C7D2FE); // soft periwinkle halo top-left
            canvas.drawCircle(w * 0.12f, h * 0.16f, w * 0.45f, glow);
            glow.setColor(0x45FED7AA); // warm apricot/peach halo mid-right
            canvas.drawCircle(w * 0.92f, h * 0.46f, w * 0.42f, glow);
            glow.setColor(0x40DDD6FE); // soft violet halo bottom-left
            canvas.drawCircle(w * 0.25f, h * 0.86f, w * 0.38f, glow);
        }
    }

    public void onCreate(Bundle state) {
        super.onCreate(state);
        Window w = getWindow();
        w.addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        if (Build.VERSION.SDK_INT >= 30) {
            w.setDecorFitsSystemWindows(false);
        }
        w.setStatusBarColor(Color.TRANSPARENT);
        w.setNavigationBarColor(Color.TRANSPARENT);

        ensurePhoneKey();

        AmbientRoot root = new AmbientRoot(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(C_BG);
        setContentView(root);
        applyLightSystemBars(w);

        // 1. Floating Frosted-Glass Top Bar
        LinearLayout topBar = new LinearLayout(this);
        topBar.setOrientation(LinearLayout.HORIZONTAL);
        topBar.setGravity(Gravity.CENTER_VERTICAL);
        topBar.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 18));
        topBar.setElevation(px(3));
        topBar.setPadding(px(16), px(12), px(14), px(12));
        LinearLayout.LayoutParams tbLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        tbLp.setMargins(px(14), px(8), px(14), px(6));
        topBar.setLayoutParams(tbLp);

        TextView appTitle = label("Pebbles", 21, C_INK, true);
        appTitle.setLetterSpacing(-0.02f);
        appTitle.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        topBar.addView(appTitle);

        guidePill = label("Guide", 12, C_ACCENT_DEEP, true);
        guidePill.setPadding(px(12), px(7), px(12), px(7));
        guidePill.setBackground(clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 12));
        LinearLayout.LayoutParams gpLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        gpLp.setMargins(0, 0, px(8), 0);
        guidePill.setLayoutParams(gpLp);
        guidePill.setOnClickListener(v -> {
            pressBounce(v);
            toggleGuide(guideOverlay.getVisibility() != View.VISIBLE);
        });
        topBar.addView(guidePill);
        pairPill = new Button(this);
        pairPill.setAllCaps(false);
        pairPill.setTextSize(12);
        pairPill.setTypeface(fMed);
        pairPill.setMinWidth(0);
        pairPill.setMinimumWidth(0);
        pairPill.setMinHeight(px(48));
        pairPill.setMinimumHeight(px(48));
        pairPill.setPadding(px(12), 0, px(12), 0);
        LinearLayout.LayoutParams pairLayout = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, px(48));
        pairLayout.setMargins(px(6), 0, px(6), 0);
        topBar.addView(pairPill, pairLayout);
        pairPill.setOnClickListener(v -> {
            pressBounce(v);
            confirmReceiver();
        });
        refreshPairPill();

        queuePill = label("Q: 0", 12, C_ACCENT_DEEP, true);
        queuePill.setTypeface(fMono);
        queuePill.setPadding(px(12), px(7), px(12), px(7));
        queuePill.setBackground(clayBg(C_PILL_BG, 0xFFD4DBF7, 0xFFB8C2E6, 0xFFFFFFFF, 12));
        topBar.addView(queuePill);
        root.addView(topBar);

        // 2. Page Host (with Ease-In-Ease-Out Sliding Transitions)
        FrameLayout pageHost = new FrameLayout(this);
        pageHost.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));

        pageAuto = buildAutoPage();
        pageShare = buildSharePage();
        pageLaptop = buildLaptopPage();
        guideOverlay = buildGuideOverlay();
        guideOverlay.setVisibility(View.GONE);

        pageHost.addView(wrapScroll(pageAuto));
        pageHost.addView(wrapScroll(pageShare));
        pageHost.addView(wrapScroll(pageLaptop));
        pageHost.addView(guideOverlay);
        root.addView(pageHost);

        // 3. Floating Glassmorphic Bottom Dock with Sliding Indigo Clay Indicator
        bottomDockWrap = new LinearLayout(this);
        bottomDockWrap.setOrientation(LinearLayout.VERTICAL);
        bottomDockWrap.setPadding(px(14), px(4), px(14), px(10));

        FrameLayout dockCard = new FrameLayout(this);
        dockCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 22));
        dockCard.setElevation(px(6));
        dockCard.setPadding(px(5), px(5), px(5), px(5));

        navHighlight = new LinearLayout(this);
        navHighlight.setOrientation(LinearLayout.HORIZONTAL);
        navHighlight.setLayoutParams(new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, px(48)));
        navPillSlide = new View(this);
        navPillSlide.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 16));
        navPillSlide.setLayoutParams(new LinearLayout.LayoutParams(0, px(48), 1f));
        navHighlight.addView(navPillSlide);
        View spacer1 = new View(this);
        spacer1.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 2f));
        navHighlight.addView(spacer1);
        dockCard.addView(navHighlight);

        LinearLayout navRow = new LinearLayout(this);
        navRow.setOrientation(LinearLayout.HORIZONTAL);
        navRow.setLayoutParams(new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, px(48)));
        String[] tabNames = { "Auto", "Share", "Laptop" };
        for (int i = 0; i < 3; i++) {
            final int idx = i;
            TextView tab = label(tabNames[i], 14, C_MUTED, true);
            tab.setGravity(Gravity.CENTER);
            tab.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f));
            tab.setOnClickListener(v -> {
                pressBounce(v);
                if (idx == 2)
                    openLaptopTab();
                else
                    showTab(idx);
            });
            navTabs[i] = tab;
            navRow.addView(tab);
        }
        dockCard.addView(navRow);
        bottomDockWrap.addView(dockCard);
        root.addView(bottomDockWrap);

        // WindowInsets listener: zero overlap with status bar, cutout, IME, or nav bar
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int l = 0, t = 0, r = 0, b = 0;
            if (Build.VERSION.SDK_INT >= 30) {
                Insets sys = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                Insets ime = insets.getInsets(WindowInsets.Type.ime());
                l = sys.left;
                t = sys.top;
                r = sys.right;
                b = Math.max(sys.bottom, ime.bottom);
            } else {
                l = insets.getSystemWindowInsetLeft();
                t = insets.getSystemWindowInsetTop();
                r = insets.getSystemWindowInsetRight();
                b = insets.getSystemWindowInsetBottom();
            }
            v.setPadding(l, t, r, 0);
            bottomDockWrap.setPadding(px(14), px(4), px(14), px(10) + b);
            return insets;
        });
        root.requestApplyInsets();

        if (!new File(getFilesDir(), "receiver.der").isFile()) {
            shareStatus.setText("Pair your Windows PC first");
        }

        // Handle incoming Android Share / Process Text intent -> jump to Share tab
        // cleanly
        CharSequence shared = getIntent().getCharSequenceExtra(Intent.EXTRA_TEXT);
        if (shared == null)
            shared = getIntent().getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT);
        if (shared != null) {
            String txt = shared.toString();
            inputBox.setText(txt);
            guessSource(txt);
            activeTab = 1;
        }

        selectSource(selectedSource);
        refreshAutoCard();
        refreshQueue();
        LiveStatus.sync(this);
        showTab(activeTab);
    }

    private ScrollView wrapScroll(LinearLayout page) {
        ScrollView sv = new ScrollView(this);
        sv.setVerticalScrollBarEnabled(false);
        sv.setFillViewport(true);
        LinearLayout pad = new LinearLayout(this);
        pad.setOrientation(LinearLayout.VERTICAL);
        pad.setPadding(px(14), px(8), px(14), px(16));
        pad.addView(page);
        sv.addView(pad);
        page.setTag(sv);
        return sv;
    }

    private LinearLayout buildAutoPage() {
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setLayoutTransition(new LayoutTransition());

        // Hero Frosted-Glass + Clay Card
        LinearLayout statusCard = new LinearLayout(this);
        statusCard.setOrientation(LinearLayout.VERTICAL);
        statusCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        statusCard.setElevation(px(4));
        statusCard.setPadding(px(16), px(16), px(16), px(16));

        LinearLayout headRow = new LinearLayout(this);
        headRow.setOrientation(LinearLayout.HORIZONTAL);
        headRow.setGravity(Gravity.CENTER_VERTICAL);

        liveDot = new TextView(this);
        liveDot.setBackground(circleBg(C_ACCENT, 0));
        LinearLayout.LayoutParams dlp = new LinearLayout.LayoutParams(px(9), px(9));
        dlp.setMargins(0, 0, px(8), 0);
        liveDot.setLayoutParams(dlp);
        headRow.addView(liveDot);

        TextView cardTitle = label("Auto-Capture", 17, C_INK, true);
        cardTitle.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        headRow.addView(cardTitle);

        autoBadge = label("Armed", 11, C_ACCENT_DEEP, true);
        autoBadge.setPadding(px(10), px(4), px(10), px(4));
        autoBadge.setBackground(glassBg(C_PILL_BG, C_BORDER, 10));
        LinearLayout.LayoutParams abLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        abLp.setMargins(0, 0, px(10), 0);
        autoBadge.setLayoutParams(abLp);
        headRow.addView(autoBadge);

        globalSwitch = makeClayToggle(C_ACCENT, 0xFFD4D8E8, CryptoBox.isGlobalAutoEnabled(this));
        globalSwitch.track.setOnClickListener(v -> {
            if (!LiveStatus.isServiceOn(this)) {
                Toast.makeText(this, "Enable Pebbles Auto-Capture first", Toast.LENGTH_SHORT).show();
                openAccessibilitySettings();
                return;
            }
            boolean next = !CryptoBox.isGlobalAutoEnabled(this);
            if (!next)
                AutoCaptureService.flushIfActive();
            CryptoBox.setGlobalAutoEnabled(this, next);
            setToggleState(globalSwitch, next, true);
            refreshAutoCard();
            LiveStatus.sync(this);
        });
        headRow.addView(globalSwitch.track);
        statusCard.addView(headRow);

        autoCountText = label("0 captured", 12, C_MUTED, false);
        autoCountText.setTypeface(fMono);
        autoCountText.setPadding(0, px(6), 0, px(12));
        statusCard.addView(autoCountText);

        // Clay Action CTA Button
        autoSetupBtn = new Button(this);
        autoSetupBtn.setAllCaps(false);
        autoSetupBtn.setTextSize(14);
        autoSetupBtn.setTypeface(fMed);
        autoSetupBtn.setMinHeight(px(48));
        autoSetupBtn.setOnClickListener(v -> {
            pressBounce(v);
            openAccessibilitySettings();
        });
        statusCard.addView(autoSetupBtn);

        // Live Activity Switch Strip (inside same glass card)
        LinearLayout liveRow = new LinearLayout(this);
        liveRow.setOrientation(LinearLayout.HORIZONTAL);
        liveRow.setGravity(Gravity.CENTER_VERTICAL);
        liveRow.setBackground(glassBg(C_GLASS_ALT, 0xFFFFFFFF, 14));
        liveRow.setPadding(px(14), px(10), px(12), px(10));
        LinearLayout.LayoutParams lrLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        lrLp.setMargins(0, px(10), 0, 0);
        liveRow.setLayoutParams(lrLp);

        TextView liveLbl = label("Live Activity Banner", 13, C_INK, true);
        liveLbl.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        liveRow.addView(liveLbl);

        liveActivitySwitch = makeClayToggle(C_ACCENT, 0xFFD4D8E8, CryptoBox.isLiveActivityEnabled(this));
        View.OnClickListener liveClick = v -> {
            boolean next = !CryptoBox.isLiveActivityEnabled(this);
            if (next && Build.VERSION.SDK_INT >= 33 && !LiveStatus.canPost(this)) {
                CryptoBox.setLiveActivityEnabled(this, true);
                requestPermissions(new String[] { "android.permission.POST_NOTIFICATIONS" }, REQ_NOTIF);
                return;
            }
            CryptoBox.setLiveActivityEnabled(this, next);
            setToggleState(liveActivitySwitch, next, true);
            LiveStatus.sync(this);
        };
        liveActivitySwitch.track.setOnClickListener(liveClick);
        liveRow.setOnClickListener(liveClick);
        liveRow.addView(liveActivitySwitch.track);
        statusCard.addView(liveRow);
        page.addView(statusCard);

        // Apps Toggle Card List (Reorganized cleanly with real sliding switches!)
        TextView appsLbl = label("AI Apps", 13, C_MUTED, true);
        appsLbl.setPadding(px(4), px(18), 0, px(8));
        page.addView(appsLbl);

        LinearLayout appsContainer = new LinearLayout(this);
        appsContainer.setOrientation(LinearLayout.VERTICAL);
        appsContainer.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        appsContainer.setElevation(px(3));
        appsContainer.setPadding(px(14), px(6), px(14), px(6));

        appToggles.clear();
        appStateLabels.clear();
        for (int i = 0; i < AUTO_APPS.length; i++) {
            final int idx = i;
            final String app = AUTO_APPS[i];
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.setMinimumHeight(px(50));
            row.setPadding(px(4), px(8), px(2), px(8));

            TextView name = label(app, 15, C_INK, true);
            name.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
            row.addView(name);

            TextView st = label("On", 12, C_ACCENT, true);
            st.setPadding(0, 0, px(10), 0);
            appStateLabels.add(st);
            row.addView(st);

            boolean curOn = CryptoBox.isAppEnabled(this, app);
            ClayToggle tg = makeClayToggle(C_ACCENT, 0xFFD4D8E8, curOn);
            appToggles.add(tg);
            row.addView(tg.track);

            View.OnClickListener appClick = v -> {
                boolean next = !CryptoBox.isAppEnabled(this, app);
                CryptoBox.setAppEnabled(this, app, next);
                setToggleState(appToggles.get(idx), next, true);
                appStateLabels.get(idx).setText(next ? "On" : "Off");
                appStateLabels.get(idx).setTextColor(next ? C_ACCENT : C_MUTED);
            };
            tg.track.setOnClickListener(appClick);
            row.setOnClickListener(appClick);
            appsContainer.addView(row);

            if (i < AUTO_APPS.length - 1) {
                View sep = new View(this);
                sep.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, px(1)));
                sep.setBackgroundColor(0xFFEAECEF);
                appsContainer.addView(sep);
            }
        }
        page.addView(appsContainer);

        return page;
    }

    private LinearLayout buildSharePage() {
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setLayoutTransition(new LayoutTransition());

        // Editor Card
        LinearLayout editorCard = new LinearLayout(this);
        editorCard.setOrientation(LinearLayout.VERTICAL);
        editorCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        editorCard.setElevation(px(4));
        editorCard.setPadding(px(14), px(12), px(14), px(14));

        // Top Tool Bar inside Editor Card
        LinearLayout topTools = new LinearLayout(this);
        topTools.setOrientation(LinearLayout.HORIZONTAL);
        topTools.setGravity(Gravity.CENTER_VERTICAL);
        topTools.setPadding(0, 0, 0, px(8));

        charCount = label("0 / 32k", 12, C_MUTED, false);
        charCount.setTypeface(fMono);
        charCount.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        topTools.addView(charCount);

        TextView pasteBtn = label("Paste", 13, C_ACCENT_DEEP, true);
        pasteBtn.setGravity(Gravity.CENTER);
        pasteBtn.setMinHeight(px(42));
        pasteBtn.setMinWidth(px(70));
        pasteBtn.setPadding(px(14), 0, px(14), 0);
        pasteBtn.setBackground(clayBg(C_PILL_BG, 0xFFD4DBF7, 0xFFB8C2E6, 0xFFFFFFFF, 12));
        pasteBtn.setOnClickListener(v -> {
            pressBounce(v);
            ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (cm != null && cm.hasPrimaryClip() && cm.getPrimaryClip().getItemCount() > 0) {
                CharSequence t = cm.getPrimaryClip().getItemAt(0).coerceToText(this);
                if (t != null) {
                    inputBox.setText(t);
                    guessSource(t.toString());
                }
            }
        });
        topTools.addView(pasteBtn);

        TextView clearBtn = label("Clear", 13, C_DANGER, true);
        clearBtn.setGravity(Gravity.CENTER);
        clearBtn.setMinHeight(px(42));
        clearBtn.setMinWidth(px(68));
        clearBtn.setPadding(px(14), 0, px(14), 0);
        LinearLayout.LayoutParams clLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        clLp.setMargins(px(8), 0, 0, 0);
        clearBtn.setLayoutParams(clLp);
        clearBtn.setBackground(clayBg(C_DANGER_BG, 0xFFFAD1D1, 0xFFE5B4B4, 0xFFFFFFFF, 12));
        clearBtn.setOnClickListener(v -> {
            pressBounce(v);
            inputBox.setText("");
            shareStatus.setText("Cleared");
            shareStatus.setTextColor(C_MUTED);
        });
        topTools.addView(clearBtn);
        editorCard.addView(topTools);

        inputBox = new EditText(this);
        inputBox.setMinLines(4);
        inputBox.setMaxLines(7);
        inputBox.setHint("Paste or share text");
        inputBox.setTextSize(15);
        inputBox.setTypeface(fReg);
        inputBox.setTextColor(C_INK);
        inputBox.setHintTextColor(C_MUTED);
        inputBox.setBackground(glassBg(0xFFFFFFFF, C_BORDER, 14));
        inputBox.setPadding(px(12), px(10), px(12), px(10));
        inputBox.setGravity(Gravity.TOP | Gravity.START);
        inputBox.setSaveEnabled(false);
        editorCard.addView(inputBox);
        page.addView(editorCard);

        inputBox.addTextChangedListener(new TextWatcher() {
            public void beforeTextChanged(CharSequence s, int a, int b, int c) {
            }

            public void onTextChanged(CharSequence s, int a, int b, int c) {
            }

            public void afterTextChanged(Editable s) {
                int len = s.toString().trim().length();
                charCount.setText(len + " / 32k");
                charCount.setTextColor(len > 32000 ? C_DANGER : C_MUTED);
            }
        });

        // Source Clay Pill Selector (2x4 Grid)
        TextView srcLbl = label("Source App", 13, C_MUTED, true);
        srcLbl.setPadding(px(4), px(14), 0, px(8));
        page.addView(srcLbl);

        sourceChips.clear();
        for (int r = 0; r < SOURCES.length; r += 2) {
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            LinearLayout.LayoutParams rLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT);
            rLp.setMargins(0, 0, 0, px(8));
            row.setLayoutParams(rLp);
            for (int c = 0; c < 2; c++) {
                int idx = r + c;
                if (idx >= SOURCES.length) {
                    View sp = new View(this);
                    LinearLayout.LayoutParams sLp = new LinearLayout.LayoutParams(0, px(48), 1f);
                    sLp.setMargins(px(4), 0, 0, 0);
                    sp.setLayoutParams(sLp);
                    row.addView(sp);
                    continue;
                }
                final String src = SOURCES[idx];
                TextView cell = label(src, 14, C_INK, false);
                cell.setGravity(Gravity.CENTER);
                cell.setMinHeight(px(48));
                LinearLayout.LayoutParams cLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT,
                        1f);
                cLp.setMargins(c == 0 ? 0 : px(4), 0, c == 0 ? px(4) : 0, 0);
                cell.setLayoutParams(cLp);
                cell.setOnClickListener(v -> {
                    pressBounce(v);
                    selectSource(src);
                });
                sourceChips.add(cell);
                row.addView(cell);
            }
            page.addView(row);
        }

        // Tactile 3D Clay Primary CTA
        Button saveBtn = new Button(this);
        saveBtn.setText("Encrypt & Queue");
        saveBtn.setAllCaps(false);
        saveBtn.setTextSize(15);
        saveBtn.setTypeface(fMed);
        saveBtn.setTextColor(C_ON_ACCENT);
        saveBtn.setMinHeight(px(54));
        saveBtn.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 16));
        LinearLayout.LayoutParams svLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        svLp.setMargins(0, px(8), 0, 0);
        saveBtn.setLayoutParams(svLp);
        saveBtn.setOnClickListener(v -> {
            pressBounce(v);
            String s = inputBox.getText().toString().trim();
            if (s.isEmpty() || s.length() > 32000 || s.matches("(?i)https?://\\S+")) {
                shareStatus.setText("Enter 1-32k chars (not link)");
                shareStatus.setTextColor(C_DANGER);
                return;
            }
            try {
                CryptoBox.queue(this, selectedSource, s);
                inputBox.setText("");
                confirmClearQueue = false;
                refreshQueue();
                LiveStatus.sync(this);
                shareStatus.setText("Queued · Syncs via USB");
                shareStatus.setTextColor(C_ACCENT);
            } catch (Exception e) {
                shareStatus.setText("Queue Failed · Check Pairing");
                shareStatus.setTextColor(C_DANGER);
            }
        });
        page.addView(saveBtn);

        shareStatus = label("Syncs via USB", 12, C_MUTED, false);
        shareStatus.setPadding(px(4), px(8), 0, 0);
        page.addView(shareStatus);

        clearQueueBtn = new Button(this);
        clearQueueBtn.setAllCaps(false);
        clearQueueBtn.setTextSize(14);
        clearQueueBtn.setTypeface(fMed);
        clearQueueBtn.setTextColor(C_DANGER);
        clearQueueBtn.setMinHeight(px(48));
        clearQueueBtn.setBackground(clayBg(C_DANGER_BG, 0xFFFAD1D1, 0xFFE5B4B4, 0xFFFFFFFF, 14));
        LinearLayout.LayoutParams cqLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT);
        cqLp.setMargins(0, px(12), 0, 0);
        clearQueueBtn.setLayoutParams(cqLp);
        clearQueueBtn.setOnClickListener(v -> {
            pressBounce(v);
            if (!confirmClearQueue) {
                confirmClearQueue = true;
                clearQueueBtn.setText("Confirm Clear");
                return;
            }
            File dir = getExternalFilesDir(null);
            if (dir != null && dir.listFiles() != null) {
                for (File f : dir.listFiles())
                    if (f.getName().endsWith(".pbu"))
                        f.delete();
            }
            confirmClearQueue = false;
            refreshQueue();
            LiveStatus.sync(this);
            shareStatus.setText("Queue Cleared");
            shareStatus.setTextColor(C_MUTED);
        });
        page.addView(clearQueueBtn);
        return page;
    }

    private LinearLayout buildLaptopPage() {
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setLayoutTransition(new LayoutTransition());

        // Lock Card
        lockCard = new LinearLayout(this);
        lockCard.setOrientation(LinearLayout.VERTICAL);
        lockCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        lockCard.setElevation(px(4));
        lockCard.setPadding(px(16), px(18), px(16), px(18));

        TextView lockTitle = label("Device Lock Required", 16, C_INK, true);
        lockTitle.setPadding(0, 0, 0, px(14));
        lockCard.addView(lockTitle);
        laptopCountStatus = label("Connect by USB for the automatic share summary.", 13, C_MUTED, false);
        laptopCountStatus.setPadding(0, 0, 0, px(14));
        lockCard.addView(laptopCountStatus);

        Button unlockBtn = new Button(this);
        unlockBtn.setText("Unlock Chats");
        unlockBtn.setAllCaps(false);
        unlockBtn.setTextSize(15);
        unlockBtn.setTypeface(fMed);
        unlockBtn.setTextColor(C_ON_ACCENT);
        unlockBtn.setMinHeight(px(50));
        unlockBtn.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 14));
        unlockBtn.setOnClickListener(v -> {
            pressBounce(v);
            openLaptopTab();
        });
        lockCard.addView(unlockBtn);
        page.addView(lockCard);

        // Browse Pane
        browsePane = new LinearLayout(this);
        browsePane.setOrientation(LinearLayout.VERTICAL);
        browsePane.setVisibility(View.GONE);

        laptopSearch = new EditText(this);
        laptopSearch.setHint("Search chats");
        laptopSearch.setTextSize(14);
        laptopSearch.setTextColor(C_INK);
        laptopSearch.setHintTextColor(C_MUTED);
        laptopSearch.setMinHeight(px(48));
        laptopSearch.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 14));
        laptopSearch.setElevation(px(2));
        laptopSearch.setPadding(px(14), px(10), px(14), px(10));
        laptopSearch.addTextChangedListener(new TextWatcher() {
            public void beforeTextChanged(CharSequence s, int a, int b, int c) {
            }

            public void onTextChanged(CharSequence s, int a, int b, int c) {
            }

            public void afterTextChanged(Editable s) {
                renderLaptopList(s.toString().trim());
            }
        });
        browsePane.addView(laptopSearch);

        laptopStatus = label("No Synced Chats", 12, C_MUTED, true);
        laptopStatus.setTypeface(fMono);
        laptopStatus.setPadding(px(4), px(10), 0, px(10));
        browsePane.addView(laptopStatus);

        emptySearchText = label("No Matches", 14, C_MUTED, false);
        emptySearchText.setPadding(px(4), px(12), 0, px(8));
        emptySearchText.setVisibility(View.GONE);
        browsePane.addView(emptySearchText);

        clearSearchBtn = new Button(this);
        clearSearchBtn.setText("Clear Search");
        clearSearchBtn.setAllCaps(false);
        clearSearchBtn.setTextSize(14);
        clearSearchBtn.setTextColor(C_INK);
        clearSearchBtn.setMinHeight(px(48));
        clearSearchBtn.setBackground(clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 12));
        clearSearchBtn.setVisibility(View.GONE);
        clearSearchBtn.setOnClickListener(v -> {
            pressBounce(v);
            laptopSearch.setText("");
        });
        browsePane.addView(clearSearchBtn);

        laptopList = new LinearLayout(this);
        laptopList.setOrientation(LinearLayout.VERTICAL);
        browsePane.addView(laptopList);
        page.addView(browsePane);

        // Reader View (replaces browse list when open)
        readerPane = new LinearLayout(this);
        readerPane.setOrientation(LinearLayout.VERTICAL);
        readerPane.setVisibility(View.GONE);

        LinearLayout readerTop = new LinearLayout(this);
        readerTop.setOrientation(LinearLayout.HORIZONTAL);
        readerTop.setGravity(Gravity.CENTER_VERTICAL);
        readerTop.setPadding(0, 0, 0, px(12));

        TextView backBtn = label("← Back", 14, C_ACCENT_DEEP, true);
        backBtn.setGravity(Gravity.CENTER);
        backBtn.setMinHeight(px(46));
        backBtn.setPadding(px(14), 0, px(14), 0);
        backBtn.setBackground(clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 12));
        backBtn.setOnClickListener(v -> {
            pressBounce(v);
            closeReader();
        });
        readerTop.addView(backBtn);

        readerTitle = label("", 16, C_INK, true);
        readerTitle.setMaxLines(2);
        readerTitle.setEllipsize(TextUtils.TruncateAt.END);
        LinearLayout.LayoutParams rtLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        rtLp.setMargins(px(12), 0, 0, 0);
        readerTitle.setLayoutParams(rtLp);
        readerTop.addView(readerTitle);
        readerPane.addView(readerTop);

        readerMeta = label("", 12, C_ACCENT, true);
        readerMeta.setPadding(px(2), 0, 0, px(10));
        readerPane.addView(readerMeta);

        LinearLayout bodyCard = new LinearLayout(this);
        bodyCard.setOrientation(LinearLayout.VERTICAL);
        bodyCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        bodyCard.setElevation(px(3));
        bodyCard.setPadding(px(16), px(14), px(16), px(14));

        readerBody = label("", 14, C_INK, false);
        readerBody.setLineSpacing(0f, 1.38f);
        readerBody.setTextIsSelectable(true);
        bodyCard.addView(readerBody);
        readerPane.addView(bodyCard);

        LinearLayout readerActions = new LinearLayout(this);
        readerActions.setOrientation(LinearLayout.HORIZONTAL);
        readerActions.setPadding(0, px(12), 0, 0);

        Button copyBtn = new Button(this);
        copyBtn.setText("Copy");
        copyBtn.setAllCaps(false);
        copyBtn.setTextSize(14);
        copyBtn.setTypeface(fMed);
        copyBtn.setTextColor(C_ACCENT_DEEP);
        copyBtn.setMinHeight(px(48));
        copyBtn.setBackground(clayBg(C_PILL_BG, 0xFFD4DBF7, 0xFFB8C2E6, 0xFFFFFFFF, 14));
        LinearLayout.LayoutParams cbLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        cbLp.setMargins(0, 0, px(5), 0);
        copyBtn.setLayoutParams(cbLp);
        copyBtn.setOnClickListener(v -> {
            pressBounce(v);
            ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (cm != null) {
                cm.setPrimaryClip(ClipData.newPlainText("Pebbles Context", currentReaderText));
                Toast.makeText(this, "Copied", Toast.LENGTH_SHORT).show();
            }
        });

        Button shareBtn = new Button(this);
        shareBtn.setText("Share to AI");
        shareBtn.setAllCaps(false);
        shareBtn.setTextSize(14);
        shareBtn.setTypeface(fMed);
        shareBtn.setTextColor(C_ON_ACCENT);
        shareBtn.setMinHeight(px(48));
        shareBtn.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 14));
        LinearLayout.LayoutParams sbLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        sbLp.setMargins(px(5), 0, 0, 0);
        shareBtn.setLayoutParams(sbLp);
        shareBtn.setOnClickListener(v -> {
            pressBounce(v);
            Intent sendIntent = new Intent(Intent.ACTION_SEND);
            sendIntent.setType("text/plain");
            sendIntent.putExtra(Intent.EXTRA_TEXT, currentReaderText);
            startActivity(Intent.createChooser(sendIntent, "Share to AI"));
        });

        readerActions.addView(copyBtn);
        readerActions.addView(shareBtn);
        readerPane.addView(readerActions);
        page.addView(readerPane);

        return page;
    }

    private void openAccessibilitySettings() {
        Toast.makeText(this, "Enable Pebbles Auto-Capture", Toast.LENGTH_SHORT).show();
        try {
            startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));
        } catch (Exception ex) {
            startActivity(new Intent(Settings.ACTION_SETTINGS));
        }
    }

    private void applyLightSystemBars(Window w) {
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsetsController ic = w.getInsetsController();
            if (ic != null) {
                int light = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                        | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                ic.setSystemBarsAppearance(light, light);
            }
        } else {
            w.getDecorView().setSystemUiVisibility(
                    View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        }
    }

    private ScrollView buildGuideOverlay() {
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);

        LinearLayout headerCard = new LinearLayout(this);
        headerCard.setOrientation(LinearLayout.HORIZONTAL);
        headerCard.setGravity(Gravity.CENTER_VERTICAL);
        headerCard.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 20));
        headerCard.setElevation(px(4));
        headerCard.setPadding(px(16), px(14), px(14), px(14));
        LinearLayout.LayoutParams hcLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        hcLp.setMargins(0, 0, 0, px(12));
        headerCard.setLayoutParams(hcLp);

        TextView gt = label("User Guide", 18, C_INK, true);
        gt.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        headerCard.addView(gt);

        TextView closeBtn = label("Close", 13, C_ON_ACCENT, true);
        closeBtn.setGravity(Gravity.CENTER);
        closeBtn.setMinHeight(px(40));
        closeBtn.setPadding(px(14), 0, px(14), 0);
        closeBtn.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 12));
        closeBtn.setOnClickListener(v -> { pressBounce(v); toggleGuide(false); });
        headerCard.addView(closeBtn);
        page.addView(headerCard);

        String[][] items = {
            { "1 · Auto-Capture", "Tap Enable Service once in the Auto tab. Open a chat and it is saved with who said what. Start pages and chat lists are skipped. Pebbles on your PC joins it with the same chat from Share or the browser." },
            { "2 · WhatsApp Meta AI Lock", "For WhatsApp / WA Business, Pebbles checks the top bar and captures ONLY when the header reads Meta AI. Personal friend and group chats are never read." },
            { "3 · Share Tab & Queue", "Select text in any app -> Share -> Pebbles (or paste manually), choose the AI source chip, and tap Encrypt & Queue. Q: N shows packets waiting for USB sync." },
            { "4 · Automatic USB Sync (45s)", "Plug phone into your Windows PC with USB debugging allowed. Pebbles Desktop pulls .pbu packets every 45s with RSA-3072 + AES-GCM (zero internet permission)." },
            { "5 · Laptop Chats Reader", "Tap 'Send chats to the phone' on Windows to send recent non-Personal summaries back to your phone. Reading them unlocks with your phone PIN / fingerprint." }
        };
        for (String[] it : items) {
            LinearLayout card = new LinearLayout(this);
            card.setOrientation(LinearLayout.VERTICAL);
            card.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 18));
            card.setElevation(px(3));
            card.setPadding(px(16), px(14), px(16), px(14));
            LinearLayout.LayoutParams cLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            cLp.setMargins(0, 0, 0, px(10));
            card.setLayoutParams(cLp);
            TextView h = label(it[0], 14, C_ACCENT_DEEP, true);
            h.setPadding(0, 0, 0, px(4));
            TextView b = label(it[1], 13, C_INK, false);
            b.setLineSpacing(0f, 1.32f);
            card.addView(h);
            card.addView(b);
            page.addView(card);
        }

        ScrollView sv = new ScrollView(this);
        sv.setVerticalScrollBarEnabled(false);
        sv.setFillViewport(true);
        sv.setBackgroundColor(0xECF2F3FA);
        LinearLayout pad = new LinearLayout(this);
        pad.setOrientation(LinearLayout.VERTICAL);
        pad.setPadding(px(14), px(8), px(14), px(16));
        pad.addView(page);
        sv.addView(pad);
        return sv;
    }

    private void toggleGuide(boolean show) {
        if (guideOverlay == null) return;
        guideOverlay.setVisibility(show ? View.VISIBLE : View.GONE);
        if (show) {
            guideOverlay.setAlpha(0f);
            guideOverlay.setTranslationY(px(24));
            guideOverlay.animate().alpha(1f).translationY(0f).setDuration(220).setInterpolator(easeInOut).start();
            guidePill.setText("Back");
            guidePill.setTextColor(C_ON_ACCENT);
            guidePill.setBackground(clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 12));
        } else {
            guidePill.setText("Guide");
            guidePill.setTextColor(C_ACCENT_DEEP);
            guidePill.setBackground(clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 12));
        }
    }

    public void onBackPressed() {
        if (guideOverlay != null && guideOverlay.getVisibility() == View.VISIBLE) {
            toggleGuide(false);
            return;
        }
        if (activeTab == 2 && readerPane.getVisibility() == View.VISIBLE) {
            closeReader();
            return;
        }
        super.onBackPressed();
    }

    public void onRequestPermissionsResult(int req, String[] perms, int[] res) {
        super.onRequestPermissionsResult(req, perms, res);
        if (req == REQ_NOTIF) {
            boolean granted = res.length > 0 && res[0] == PackageManager.PERMISSION_GRANTED;
            CryptoBox.setLiveActivityEnabled(this, granted);
            refreshAutoCard();
            LiveStatus.sync(this);
        }
    }

    protected void onResume() {
        super.onResume();
        refreshAutoCard();
        refreshQueue();
        LiveStatus.sync(this);
        if (activeTab == 2 && unlockedSession && (readerPane.getVisibility() != View.VISIBLE
                || System.currentTimeMillis() >= nextLaptopExpiry)) {
            loadLaptopChats();
        }
        laptopRefresh.removeCallbacks(refreshLaptopView);
        if (activeTab == 2) laptopRefresh.postDelayed(refreshLaptopView, 5000);
    }

    protected void onPause() {
        laptopRefresh.removeCallbacks(refreshLaptopView);
        if (pulseAnim != null)
            pulseAnim.cancel();
        super.onPause();
    }

    private void showTab(int idx) {
        if (guideOverlay != null && guideOverlay.getVisibility() == View.VISIBLE) toggleGuide(false);
        int prev = activeTab;
        activeTab = idx;
        laptopRefresh.removeCallbacks(refreshLaptopView);
        if (idx == 2) {
            refreshCountCard();
            laptopRefresh.postDelayed(refreshLaptopView, 5000);
        }
        View[] scrolls = { (View) pageAuto.getTag(), (View) pageShare.getTag(), (View) pageLaptop.getTag() };
        float dir = idx >= prev ? 1f : -1f;

        for (int i = 0; i < 3; i++) {
            boolean on = i == idx;
            if (on) {
                scrolls[i].setVisibility(View.VISIBLE);
                scrolls[i].setAlpha(0f);
                scrolls[i].setTranslationX(dir * px(36));
                scrolls[i].animate().alpha(1f).translationX(0f).setDuration(240).setInterpolator(easeInOut).start();
            } else {
                scrolls[i].setVisibility(View.GONE);
            }
            navTabs[i].setTextColor(on ? C_ON_ACCENT : C_MUTED);
        }

        // Slide Clay Dock Pill with Ease-In-Ease-Out
        navPillSlide.post(() -> {
            int tabW = navHighlight.getWidth() / 3;
            navPillSlide.animate().translationX(idx * tabW).setDuration(260).setInterpolator(easeInOut).start();
        });

        if (idx == 2) {
            lockCard.setVisibility(unlockedSession ? View.GONE : View.VISIBLE);
            if (!unlockedSession) {
                browsePane.setVisibility(View.GONE);
                readerPane.setVisibility(View.GONE);
            }
        }
    }

    private void openLaptopTab() {
        showTab(2);
        if (!unlockedSession) {
            KeyguardManager km = (KeyguardManager) getSystemService(Context.KEYGUARD_SERVICE);
            if (km != null && km.isDeviceSecure()) {
                Intent i = km.createConfirmDeviceCredentialIntent("Unlock Laptop Chats", "Verify device lock");
                if (i != null) {
                    startActivityForResult(i, REQ_AUTH);
                    return;
                }
            }
            unlockedSession = true;
        }
        lockCard.setVisibility(View.GONE);
        loadLaptopChats();
    }

    private void refreshPairPill() {
        if (pairPill == null) return;
        File external = getExternalFilesDir(null);
        boolean pending = external != null && new File(external, "pending_receiver.der").isFile();
        boolean paired = new File(getFilesDir(), "receiver.der").isFile();
        pairPill.setText(pending ? "Confirm PC" : paired ? "PC paired" : "Pair PC");
        pairPill.setContentDescription(pending ? "Confirm PC pairing" : paired ? "PC pairing details" : "Pair PC");
        pairPill.setTextColor(pending ? C_ON_ACCENT : C_ACCENT_DEEP);
        pairPill.setBackground(pending
                ? clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 12)
                : clayBg(C_PILL_BG, 0xFFD4DBF7, 0xFFB8C2E6, 0xFFFFFFFF, 12));
    }

    /** The key waiting for the phone lock. What was shown is what gets saved, even if the file changes meanwhile. */
    private PublicKey pendingReceiver;

    private byte[] savedReceiver() {
        try {
            return CryptoBox.receiverKey(new File(getFilesDir(), "receiver.der")).getEncoded();
        } catch (Exception none) {
            return null;
        }
    }

    private void confirmReceiver() {
        File external = getExternalFilesDir(null);
        if (external == null) return;
        File pending = new File(external, "pending_receiver.der");
        byte[] saved = savedReceiver();
        if (!pending.isFile()) {
            android.app.AlertDialog.Builder box = new android.app.AlertDialog.Builder(this)
                .setTitle(saved != null ? "This phone sends to one PC" : "Pair your Windows PC")
                .setMessage(saved != null
                    ? "Code of your PC: " + CryptoBox.code(saved) + "\n\nNo other computer can read these chats, even with the cable connected."
                    : "Connect the USB cable, open Pebbles on Windows, then choose Settings, Website chats, Pair phone.")
                .setPositiveButton("Done", null);
            if (saved != null) box.setNegativeButton("Remove this PC", (dialog, which) -> {
                new File(getFilesDir(), "receiver.der").delete();
                refreshQueue();
                Toast.makeText(this, "Removed. Nothing is collected until you pair a PC.", Toast.LENGTH_LONG).show();
            });
            box.show();
            return;
        }
        try {
            PublicKey receiver = CryptoBox.receiverKey(pending);
            boolean other = saved != null && !java.util.Arrays.equals(saved, receiver.getEncoded());
            int waiting = CryptoBox.queueCount(this);
            new android.app.AlertDialog.Builder(this)
                .setTitle(other ? "A different PC wants your chats" : "Pair this PC?")
                .setMessage("Code: " + CryptoBox.code(receiver.getEncoded())
                    + "\n\nPair only if this is your own PC and Pebbles there shows the same code. That PC will get the chats you collect on this phone."
                    + (other ? "\n\nYour PC until now gets nothing more." + (waiting > 0 ? " " + waiting + " waiting chats are removed, only the old PC could open them." : "") : ""))
                .setNegativeButton("Do not pair", (dialog, which) -> {
                    pending.delete();
                    refreshPairPill();
                })
                .setPositiveButton("Pair", (dialog, which) -> {
                    KeyguardManager lock = (KeyguardManager) getSystemService(Context.KEYGUARD_SERVICE);
                    Intent ask = lock != null && lock.isDeviceSecure()
                            ? lock.createConfirmDeviceCredentialIntent("Pair this PC", "Unlock to send your chats to this PC") : null;
                    if (ask == null) {
                        Toast.makeText(this, "Set a screen lock on this phone first. It keeps others from pairing their PC.", Toast.LENGTH_LONG).show();
                        return;
                    }
                    pendingReceiver = receiver;
                    startActivityForResult(ask, REQ_PAIR);
                }).show();
        } catch (Exception failure) {
            Toast.makeText(this, "On Windows, open Settings, Website chats and choose Pair phone.", Toast.LENGTH_LONG).show();
        }
    }

    private void saveReceiver(PublicKey receiver) {
        byte[] saved = savedReceiver();
        android.util.AtomicFile stored = new android.util.AtomicFile(new File(getFilesDir(), "receiver.der"));
        FileOutputStream stream = null;
        try {
            stream = stored.startWrite();
            stream.write(receiver.getEncoded());
            stored.finishWrite(stream);
            stream = null;
            if (saved != null && !java.util.Arrays.equals(saved, receiver.getEncoded())) CryptoBox.clearQueue(this);
            new File(getExternalFilesDir(null), "pending_receiver.der").delete();
            CryptoBox.queue(this, "PairCheck", "PairCheck");
            refreshPairPill();
            refreshQueue();
            shareStatus.setText("PC paired · Ready to share");
            shareStatus.setTextColor(C_ACCENT_DEEP);
            Toast.makeText(this, "PC paired. Use Get new chats on Windows to check the connection.", Toast.LENGTH_LONG).show();
        } catch (Exception failure) {
            if (stream != null) stored.failWrite(stream);
            Toast.makeText(this, "Could not complete pairing. Retry on Windows.", Toast.LENGTH_LONG).show();
        }
    }

    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_PAIR) {
            PublicKey receiver = pendingReceiver;
            pendingReceiver = null;
            if (res == RESULT_OK && receiver != null) saveReceiver(receiver);
        }
        if (req == REQ_AUTH && res == RESULT_OK) {
            unlockedSession = true;
            lockCard.setVisibility(View.GONE);
            showTab(2);
            loadLaptopChats();
        }
    }

    private void refreshAutoCard() {
        boolean svcOn = LiveStatus.isServiceOn(this);
        boolean armed = svcOn && CryptoBox.isGlobalAutoEnabled(this);
        int count = CryptoBox.autoCount(this);

        if (pulseAnim != null) {
            pulseAnim.cancel();
            pulseAnim = null;
        }
        liveDot.setBackground(circleBg(armed ? C_ACCENT : svcOn ? C_MUTED : C_TERRA, 0));
        if (armed) {
            pulseAnim = ObjectAnimator.ofFloat(liveDot, "alpha", 1.0f, 0.25f);
            pulseAnim.setDuration(1050);
            pulseAnim.setRepeatMode(ValueAnimator.REVERSE);
            pulseAnim.setRepeatCount(ValueAnimator.INFINITE);
            pulseAnim.start();
        } else {
            liveDot.setAlpha(1f);
        }

        setToggleState(globalSwitch, armed, false);
        setToggleState(liveActivitySwitch, CryptoBox.isLiveActivityEnabled(this) && LiveStatus.canPost(this), false);

        if (!svcOn) {
            autoBadge.setText("Setup");
            autoBadge.setTextColor(C_TERRA);
            autoBadge.setBackground(glassBg(C_TERRA_BG, C_TERRA, 10));
            autoCountText.setText(count + " captured · Tap Enable");
            autoSetupBtn.setText("Enable Service");
            autoSetupBtn.setTextColor(C_ON_ACCENT);
            autoSetupBtn.setBackground(clayBg(C_TERRA_TOP, C_TERRA, 0xFFA24422, 0x55FFFFFF, 14));
        } else {
            autoBadge.setText(armed ? "Armed" : "Paused");
            autoBadge.setTextColor(armed ? C_ACCENT_DEEP : C_MUTED);
            autoBadge.setBackground(glassBg(armed ? C_PILL_BG : C_GLASS_ALT, C_BORDER, 10));
            autoCountText.setText(count + " captured");
            autoSetupBtn.setText("Service Settings");
            autoSetupBtn.setTextColor(C_INK);
            autoSetupBtn.setBackground(clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 14));
        }

        for (int i = 0; i < AUTO_APPS.length; i++) {
            boolean on = CryptoBox.isAppEnabled(this, AUTO_APPS[i]);
            setToggleState(appToggles.get(i), on, false);
            appStateLabels.get(i).setText(on ? "On" : "Off");
            appStateLabels.get(i).setTextColor(on ? C_ACCENT : C_MUTED);
        }
    }

    private void selectSource(String src) {
        selectedSource = src;
        for (int i = 0; i < SOURCES.length; i++) {
            boolean active = SOURCES[i].equals(selectedSource);
            TextView cell = sourceChips.get(i);
            cell.setTextColor(active ? C_ON_ACCENT : C_INK);
            cell.setTypeface(active ? fMed : fReg);
            cell.setBackground(active
                    ? clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 14)
                    : clayBg(C_CLAY_WHITE, 0xFFF2F3FA, C_CLAY_SHADOW, 0xFFFFFFFF, 14));
        }
    }

    private void guessSource(String txt) {
        String low = txt.toLowerCase();
        if (low.contains("claude"))
            selectSource("Claude");
        else if (low.contains("gemini"))
            selectSource("Gemini");
        else if (low.contains("antigravity"))
            selectSource("Antigravity");
        else if (low.contains("perplexity"))
            selectSource("Perplexity");
        else if (low.contains("copilot"))
            selectSource("Copilot");
        else if (low.contains("grok"))
            selectSource("Grok");
        else if (low.contains("meta ai") || low.contains("whatsapp"))
            selectSource("Meta AI");
        else if (low.contains("chatgpt"))
            selectSource("ChatGPT");
    }

    private void refreshQueue() {
        int count = CryptoBox.queueCount(this);
        queuePill.setText("Q: " + count);
        queuePill.setContentDescription(count + " encrypted shares waiting for USB");
        refreshPairPill();
        queuePill.setTextColor(count > 0 ? C_ON_ACCENT : C_ACCENT_DEEP);
        queuePill.setBackground(count > 0
                ? clayBg(C_ACCENT_TOP, C_ACCENT, C_ACCENT_DEEP, 0x55FFFFFF, 12)
                : clayBg(C_PILL_BG, 0xFFD4DBF7, 0xFFB8C2E6, 0xFFFFFFFF, 12));
        clearQueueBtn.setVisibility(count > 0 ? View.VISIBLE : View.GONE);
        clearQueueBtn.setText("Clear Queue (" + count + ")");
    }

    private void ensurePhoneKey() {
        try {
            File dir = getExternalFilesDir(null);
            if (dir == null)
                return;
            boolean modern = android.os.Build.VERSION.SDK_INT >= 35;
            String alias = modern ? KEY_ALIAS_SHA256 : KEY_ALIAS_SHA1;
            KeyStore ks = KeyStore.getInstance("AndroidKeyStore");
            ks.load(null);
            if (!ks.containsAlias(alias)) {
                KeyPairGenerator generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, "AndroidKeyStore");
                KeyGenParameterSpec.Builder builder = new KeyGenParameterSpec.Builder(alias,
                        KeyProperties.PURPOSE_DECRYPT | KeyProperties.PURPOSE_ENCRYPT)
                        .setDigests(modern ? KeyProperties.DIGEST_SHA256 : KeyProperties.DIGEST_SHA1)
                        .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_RSA_OAEP)
                        .setKeySize(2048);
                if (modern) builder.setMgf1Digests(KeyProperties.DIGEST_SHA256);
                generator.initialize(builder.build());
                generator.generateKeyPair();
            }
            try (FileOutputStream out = new FileOutputStream(new File(dir, "phone_pub.der"))) {
                out.write(ks.getCertificate(alias).getPublicKey().getEncoded());
            }
            try (FileOutputStream out = new FileOutputStream(new File(dir, "phone_crypto.txt"))) {
                out.write((modern ? "sha256" : "sha1").getBytes(StandardCharsets.US_ASCII));
            }
        } catch (Exception ignored) {
        }
    }

    private static final long LAPTOP_WINDOW_MS = 24L * 60L * 60L * 1000L;
    private final android.os.Handler laptopRefresh = new android.os.Handler(android.os.Looper.getMainLooper());
    private long nextLaptopExpiry = Long.MAX_VALUE;
    private String laptopFilesStamp = "";
    private String laptopReportDay = "";
    private int lastPcSent = -1, lastPcPending = -1, lastPcReceived = -1;
    private String laptopSummaryAt = "";

    private long countCardStamp = -1;
    private void refreshCountCard() {
        if (laptopCountStatus == null) return;
        File dir = getExternalFilesDir(null);
        File file = dir == null ? null : new File(dir, "laptop_summary.pbc");
        if (file == null || !file.isFile() || file.lastModified() == countCardStamp) return;
        try {
            KeyStore store = KeyStore.getInstance("AndroidKeyStore");
            store.load(null);
            JSONObject counts = readLaptopPacket(file, store);
            String when = counts.optString("generated", "");
            String day = new java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.ROOT).format(new java.util.Date());
            String fromToday = day.equals(counts.optString("day", ""))
                    ? counts.optInt("sentToday") + " sent from PC today · " + counts.optInt("receivedToday") + " received by PC today\n"
                    : "";
            laptopCountStatus.setText(fromToday + counts.optInt("pending") + " eligible, unshared at last sync\nLast USB check " + when);
            countCardStamp = file.lastModified();
            android.util.Log.i("PebblesUsb", "Count-only USB summary opened");
        } catch (Exception error) {
            android.util.Log.i("PebblesUsb", "USB summary unavailable: " + error.getClass().getSimpleName());
            countCardStamp = file.lastModified();
            laptopCountStatus.setText("USB summary unavailable. Connect to your paired PC.");
        }
    }

    private File[] laptopPackets() {
        File dir = getExternalFilesDir(null);
        if (dir == null) return new File[0];
        File[] all = dir.listFiles((folder, name) -> name.equals("laptop_chats.pbc")
                || name.matches("laptop_chats-[0-9]{13}-[0-9a-f]{32}\\.pbc"));
        return all == null ? new File[0] : all;
    }

    private final Runnable refreshLaptopView = new Runnable() {
        @Override public void run() {
            if (activeTab == 2) refreshCountCard();
            if (activeTab == 2 && unlockedSession) {
                long now = System.currentTimeMillis();
                String stamp = laptopStamp(laptopPackets());
                if (now >= nextLaptopExpiry || (!stamp.equals(laptopFilesStamp) && readerPane.getVisibility() != View.VISIBLE)) {
                    loadLaptopChats();
                } else if (cachedChats.length() > 0 || !laptopSummaryAt.isEmpty()) {
                    updateLaptopSummary();
                }
            }
            if (activeTab == 2) laptopRefresh.postDelayed(this, 5000);
        }
    };

    private String laptopStamp(File[] files) {
        java.util.Arrays.sort(files, java.util.Comparator.comparing(File::getName));
        StringBuilder stamp = new StringBuilder();
        for (File file : files) stamp.append(file.getName()).append('/').append(file.lastModified()).append(';');
        File dir = getExternalFilesDir(null);
        if (dir != null) stamp.append(new File(dir, "laptop_summary.pbc").lastModified());
        return stamp.toString();
    }

    private JSONObject readLaptopPacket(File file, KeyStore store) throws Exception {
        long size = file.length();
        if (size < 286 || size > 3_000_000) throw new IOException("Unexpected USB packet size");
        byte[] all = new byte[(int)size];
        try (DataInputStream input = new DataInputStream(new FileInputStream(file))) { input.readFully(all); }
        int wrapped = (all[0] & 0xff) | ((all[1] & 0xff) << 8);
        if (wrapped < 256 || wrapped > 512 || all.length < 2 + wrapped + 12 + 16)
            throw new IOException("Unexpected key size");
        byte[] aesKey = null;
        byte[] plain = null;
        try {
            String[] aliases = { KEY_ALIAS_SHA256, KEY_ALIAS_SHA1, KEY_ALIAS, KEY_ALIAS };
            String[] digests = { "SHA-256", "SHA-1", "SHA-256", "SHA-256" };
            MGF1ParameterSpec[] mgfs = { MGF1ParameterSpec.SHA256, MGF1ParameterSpec.SHA1,
                    MGF1ParameterSpec.SHA256, MGF1ParameterSpec.SHA1 };
            for (int i = 0; i < aliases.length; i++) {
                PrivateKey key = (PrivateKey)store.getKey(aliases[i], null);
                if (key == null) continue;
                try {
                    Cipher unwrap = Cipher.getInstance("RSA/ECB/OAEPWith" + digests[i] + "AndMGF1Padding");
                    unwrap.init(Cipher.DECRYPT_MODE, key,
                            new OAEPParameterSpec(digests[i], "MGF1", mgfs[i], PSource.PSpecified.DEFAULT));
                    aesKey = unwrap.doFinal(all, 2, wrapped);
                    break;
                } catch (java.security.GeneralSecurityException unsupportedProfile) { }
            }
            if (aesKey == null) throw new java.security.GeneralSecurityException("USB viewer key mismatch");
            Cipher aes = Cipher.getInstance("AES/GCM/NoPadding");
            aes.init(Cipher.DECRYPT_MODE, new SecretKeySpec(aesKey, "AES"), new GCMParameterSpec(128, all, 2 + wrapped, 12));
            plain = aes.doFinal(all, 2 + wrapped + 12, all.length - 2 - wrapped - 12);
            return new JSONObject(new String(plain, StandardCharsets.UTF_8));
        } finally {
            if (aesKey != null) java.util.Arrays.fill(aesKey, (byte)0);
            if (plain != null) java.util.Arrays.fill(plain, (byte)0);
        }
    }

    private long laptopPacketTime(File file) {
        String name = file.getName();
        return name.equals("laptop_chats.pbc") ? file.lastModified() : Long.parseLong(name.substring(13, 26));
    }

    private void loadLaptopChats() {
        if (!unlockedSession) return;
        browsePane.setVisibility(View.VISIBLE);
        readerPane.setVisibility(View.GONE);
        currentReaderText = "";
        readerBody.setText("");
        laptopList.removeAllViews();
        cachedChats = new JSONArray();
        laptopSyncedAt = "";
        laptopReportDay = "";
        lastPcSent = lastPcPending = lastPcReceived = -1;
        laptopSummaryAt = "";
        nextLaptopExpiry = Long.MAX_VALUE;
        long now = System.currentTimeMillis();
        File[] files = laptopPackets();
        laptopFilesStamp = laptopStamp(files);
        java.util.Arrays.sort(files, java.util.Comparator.comparingLong(this::laptopPacketTime).reversed());
        java.util.Set<String> seen = new java.util.HashSet<>();
        boolean invalid = false;
        try {
            KeyStore store = KeyStore.getInstance("AndroidKeyStore");
            store.load(null);
            for (File file : files) {
                long created = laptopPacketTime(file);
                if (now - created >= LAPTOP_WINDOW_MS) { file.delete(); continue; }
                try {
                    JSONObject packet = readLaptopPacket(file, store);
                    long validUntil = Math.min(created + LAPTOP_WINDOW_MS,
                            packet.optLong("expiresMs", created + LAPTOP_WINDOW_MS));
                    if (now >= validUntil) { file.delete(); continue; }
                    nextLaptopExpiry = Math.min(nextLaptopExpiry, validUntil);
                    if (laptopSyncedAt.isEmpty()) {
                        laptopSyncedAt = packet.optString("generated", "");
                        laptopReportDay = packet.optString("day", "");
                        lastPcSent = packet.optInt("sentToday", -1);
                        lastPcPending = packet.optInt("pending", -1);
                    }
                    JSONArray chats = packet.optJSONArray("chats");
                    if (chats == null) continue;
                    for (int i = 0; i < chats.length(); i++) {
                        JSONObject chat = chats.optJSONObject(i);
                        if (chat != null && seen.add(chat.optString("id", ""))) cachedChats.put(chat);
                    }
                } catch (Exception unreadable) { invalid = true; }
            }
            File dir = getExternalFilesDir(null);
            File status = dir == null ? null : new File(dir, "laptop_summary.pbc");
            if (status != null && status.isFile()) {
                try {
                    JSONObject summary = readLaptopPacket(status, store);
                    laptopReportDay = summary.optString("day", "");
                    laptopSummaryAt = summary.optString("generated", "");
                    lastPcSent = summary.optInt("sentToday", -1);
                    lastPcReceived = summary.optInt("receivedToday", -1);
                    lastPcPending = summary.optInt("pending", -1);
                } catch (Exception unreadableSummary) { }
            }
            if (cachedChats.length() == 0 && laptopSummaryAt.isEmpty()) {
                laptopStatus.setText(invalid ? "Older USB share could not be opened. Use Pair phone on Windows if pairing changed."
                        : "No PC shares yet. Connect by USB for an automatic summary.");
            } else {
                updateLaptopSummary();
            }
            renderLaptopList(laptopSearch.getText().toString().trim());
        } catch (Exception unavailable) {
            laptopStatus.setText("Could not open USB shares. Send them again from Windows.");
        }
    }

    private java.util.Set<String> pinnedLaptopChats() {
        return new java.util.HashSet<>(getPreferences(0).getStringSet("pinned_laptop_chats", java.util.Collections.emptySet()));
    }

    private void updateLaptopSummary() {
        java.util.Set<String> pinned = pinnedLaptopChats();
        int shownPins = 0;
        for (int i = 0; i < cachedChats.length(); i++) {
            JSONObject chat = cachedChats.optJSONObject(i);
            if (chat != null && pinned.contains(chat.optString("id", ""))) shownPins++;
        }
        String day = new java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.ROOT).format(new java.util.Date());
        String status = cachedChats.length() + " available for 24h · " + shownPins + " pinned";
        if (!laptopSyncedAt.isEmpty()) status += "\nLast chat share " + laptopSyncedAt;
        if (!laptopSummaryAt.isEmpty()) status += "\nUSB summary " + laptopSummaryAt;
        if (lastPcSent >= 0 && day.equals(laptopReportDay)) {
            status += "\nToday " + lastPcSent + " sent from PC";
            if (lastPcReceived >= 0) status += " · " + lastPcReceived + " received by PC";
        }
        if (lastPcPending >= 0) status += "\n" + lastPcPending + " eligible, unshared at last sync";
        status += "\n" + CryptoBox.queueCount(this) + " phone shares waiting for USB";
        laptopStatus.setText(status);
    }

    private String chatExcerpt(JSONObject chat) {
        JSONArray messages = chat.optJSONArray("msgs");
        if (messages == null) return "";
        for (int i = messages.length() - 1; i >= 0; i--) {
            JSONObject message = messages.optJSONObject(i);
            if (message != null && !message.optString("t", "").trim().isEmpty()) {
                String text = message.optString("t").trim().replaceAll("\\s+", " ");
                return text.length() <= 145 ? text : text.substring(0, 145) + "…";
            }
        }
        return "";
    }

    private void renderLaptopList(String q) {
        laptopList.removeAllViews();
        String ql = q.toLowerCase(java.util.Locale.ROOT);
        int shown = 0;
        java.util.Set<String> pinned = pinnedLaptopChats();
        java.util.List<JSONObject> ordered = new java.util.ArrayList<>();
        for (int i = 0; i < cachedChats.length(); i++) {
            JSONObject item = cachedChats.optJSONObject(i);
            if (item != null) ordered.add(item);
        }
        ordered.sort(java.util.Comparator.comparing(chat -> !pinned.contains(chat.optString("id", ""))));
        for (JSONObject c : ordered) {
            if (c == null)
                continue;
            String title = c.optString("title", "");
            String proj = c.optString("project", "");
            String src = c.optString("source", "");
            String when = c.optString("when", "");
            if (!ql.isEmpty() && !(title.toLowerCase().contains(ql) || proj.toLowerCase().contains(ql)
                    || src.toLowerCase().contains(ql)))
                continue;

            shown++;
            LinearLayout card = new LinearLayout(this);
            card.setOrientation(LinearLayout.VERTICAL);
            card.setMinimumHeight(px(64));
            card.setBackground(glassBg(C_GLASS, 0xFFFFFFFF, 18));
            card.setElevation(px(3));
            card.setPadding(px(14), px(12), px(14), px(12));
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT);
            lp.setMargins(0, 0, 0, px(8));
            card.setLayoutParams(lp);

            TextView t = label(title, 15, C_INK, true);
            t.setMaxLines(2);
            t.setEllipsize(TextUtils.TruncateAt.END);
            TextView m = label(proj + " · " + src + " · " + when, 12, C_ACCENT, false);
            m.setMaxLines(1);
            m.setEllipsize(TextUtils.TruncateAt.END);
            m.setPadding(0, px(4), 0, 0);
            String id = c.optString("id", "");
            boolean isPinned = pinned.contains(id);
            LinearLayout row = new LinearLayout(this);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.addView(t, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
            if (!id.isEmpty()) {
                Button pin = new Button(this);
                pin.setAllCaps(false);
                pin.setText(isPinned ? "Unpin" : "Pin");
                pin.setTextSize(12);
                pin.setTextColor(C_ACCENT_DEEP);
                pin.setMinWidth(0);
                pin.setMinimumWidth(0);
                pin.setPadding(px(12), 0, px(12), 0);
                pin.setBackground(glassBg(isPinned ? C_PILL_BG : C_GLASS_ALT, C_BORDER, 12));
                pin.setContentDescription((isPinned ? "Unpin " : "Pin ") + title);
                pin.setOnClickListener(v -> {
                    java.util.Set<String> saved = pinnedLaptopChats();
                    if (!saved.add(id)) saved.remove(id);
                    getPreferences(0).edit().putStringSet("pinned_laptop_chats", saved).apply();
                    updateLaptopSummary();
                    renderLaptopList(q);
                });
                row.addView(pin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, px(48)));
            }
            card.addView(row);
            card.addView(m);
            String excerpt = chatExcerpt(c);
            if (!excerpt.isEmpty()) {
                TextView preview = label(excerpt, 13, C_MUTED, false);
                preview.setMaxLines(2);
                preview.setEllipsize(TextUtils.TruncateAt.END);
                preview.setPadding(0, px(6), 0, 0);
                card.addView(preview);
            }

            card.setAlpha(0f);
            card.setTranslationY(px(12));
            card.animate().alpha(1f).translationY(0f).setStartDelay(Math.min(shown * 32L, 260L)).setDuration(220)
                    .setInterpolator(new DecelerateInterpolator()).start();

            card.setOnClickListener(v -> {
                pressBounce(v);
                openReader(c);
            });
            laptopList.addView(card);
        }
        boolean emptyMatch = shown == 0 && cachedChats.length() > 0;
        emptySearchText.setVisibility(emptyMatch ? View.VISIBLE : View.GONE);
        clearSearchBtn.setVisibility(emptyMatch ? View.VISIBLE : View.GONE);
    }

    private void openReader(JSONObject c) {
        readerTitle.setText(c.optString("title", ""));
        readerMeta.setText(
                c.optString("project", "") + " · " + c.optString("source", "") + " · " + c.optString("when", ""));
        StringBuilder sb = new StringBuilder();
        JSONArray msgs = c.optJSONArray("msgs");
        if (msgs != null) {
            for (int i = 0; i < msgs.length(); i++) {
                JSONObject m = msgs.optJSONObject(i);
                if (m == null)
                    continue;
                sb.append(m.optString("r", "AI")).append(": ").append(m.optString("t", "")).append("\n\n");
            }
        }
        currentReaderText = "Project: " + c.optString("project", "") + " (" + c.optString("title", "") + ")\n\n"
                + sb.toString().trim();
        readerBody.setText(sb.toString().trim());
        browsePane.setVisibility(View.GONE);
        readerPane.setVisibility(View.VISIBLE);
        readerPane.setAlpha(0f);
        readerPane.setTranslationX(px(28));
        readerPane.animate().alpha(1f).translationX(0f).setDuration(220).setInterpolator(easeInOut).start();
    }

    private void closeReader() {
        readerPane.setVisibility(View.GONE);
        browsePane.setVisibility(View.VISIBLE);
        browsePane.setAlpha(0f);
        browsePane.setTranslationX(-px(24));
        browsePane.animate().alpha(1f).translationX(0f).setDuration(200).setInterpolator(easeInOut).start();
    }
}
