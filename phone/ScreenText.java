package app.pebbles.usbinbox;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/** What a chat screen says, line by line, and how several looks at it become one chat. Holds no Android code, so it is tested on the PC. */
final class ScreenText {
    static final int LONG = 20;

    static final class Line {
        final String text; final char who; final String key;
        Line(String text, char who) { this.text = text; this.who = who; this.key = letters(text); }
    }

    private static final Set<String> STOP = new HashSet<>(Arrays.asList(
        "newchat", "askanything", "messagechatgpt", "askgemini", "talktoclaude", "messageclaude", "replytoclaude", "chatwithclaude", "searchorask",
        "temporarychat", "askcopilot", "messagecopilot", "askgrok", "askperplexity", "askafollowup", "thinkharder", "deepsearch", "askmetaaiorsearch",
        "metaai", "today", "yesterday", "send", "copy", "edit", "regenerate", "share", "goodresponse", "badresponse", "thinking", "showthinking",
        "deepresearch", "model", "upgrade", "menu", "gemini", "chatgpt", "claude", "copilot", "grok", "perplexity", "sources", "listen", "retry", "more",
        "readaloud", "stop", "stopresponse", "fast", "pro", "plus", "canvas", "tools", "yousaid", "geminisaid", "chatgptsaid", "showmore", "showless",
        "talkaboutthiswithgeminilive", "tryarealtimevoiceconversation", "geminiisaiandcanmakemistakes", "readywhenyouare", "reviewyoursettings"));

    static String letters(String s) {
        StringBuilder b = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); ) { int c = s.codePointAt(i); int g = Character.getType(c); if (Character.isLetterOrDigit(c) || c < 0xFE00 && (g == Character.NON_SPACING_MARK || g == Character.COMBINING_SPACING_MARK)) b.appendCodePoint(Character.toLowerCase(c)); i += Character.charCount(c); }
        return b.toString();
    }

    /** Words of the app itself and not of the chat. */
    static boolean isApp(String text) {
        String k = letters(text);
        if (k.isEmpty() || STOP.contains(k) || text.matches("\\d{1,2}:\\d{2}(\\s?[AaPp][Mm])?")) return true;
        String t = text.toLowerCase(Locale.ROOT);
        return k.length() < 90 && (t.contains("can make mistakes") || t.contains("double-check") && t.contains("ai") || t.startsWith("good morning") && k.length() < 40);
    }

    /** The start pages of the apps show suggestions and names of old chats. They are no chat. */
    static boolean isStart(String text) {
        String k = letters(text);
        return k.length() < 60 && (k.equals("readywhenyouare") || k.endsWith("whatsonyourmind") || k.equals("anynewideastoexplore") || k.startsWith("whatcanihelp") || k.startsWith("howcanihelpyou")
            || k.startsWith("whereshouldwestart") || k.startsWith("whatareyouworkingon") || k.startsWith("whatsontheagenda"));
    }

    /** The person's words stand in a bubble at the right, the answer begins at the left edge. */
    static char who(int left, int right, int width) {
        if (width <= 0) return '-';
        if (left <= width * 0.10) return 'a';
        if (left >= width * 0.15 && right >= width * 0.84) return 'u';
        return '-';
    }

    /** Is this a page with a chat on it, and not a start page or a list? */
    static boolean isChat(List<Line> l, boolean start) {
        boolean asks = false, says = false, tells = false;
        for (Line x : l) { if (x.who == 'u') asks = true; else if (x.key.length() >= 12) says = true; if (x.key.length() >= 60) tells = true; }
        return !start && (asks && says || tells);
    }

    private static boolean same(Line a, Line b) {
        if (a.key.equals(b.key)) return true;
        return a.key.length() >= 6 && b.key.length() >= 6 && (a.key.startsWith(b.key) || b.key.startsWith(a.key));
    }

    /** Adds what the new look shows, in its place. False when it shows another chat; then nothing is changed. */
    static boolean merge(List<Line> all, List<Line> look) {
        if (all.isEmpty()) { all.addAll(look); return true; }
        int a = all.size(), b = look.size(); int[][] f = new int[a + 1][b + 1];
        for (int i = a - 1; i >= 0; i--) for (int j = b - 1; j >= 0; j--) {
            int w = same(all.get(i), look.get(j)) ? Math.min(all.get(i).key.length(), look.get(j).key.length()) >= LONG ? 1000 : 1 : 0;
            f[i][j] = Math.max(Math.max(f[i + 1][j], f[i][j + 1]), w > 0 ? f[i + 1][j + 1] + w : 0);
        }
        int longs = 0; for (Line x : look) if (x.key.length() >= LONG) longs++;
        if (f[0][0] < 1000 && (longs > 0 || f[0][0] < 2)) return false;
        List<Line> o = new ArrayList<>(a + b); int i = 0, j = 0;
        while (i < a && j < b) {
            Line x = all.get(i), y = look.get(j);
            int w = same(x, y) ? Math.min(x.key.length(), y.key.length()) >= LONG ? 1000 : 1 : 0;
            if (w > 0 && f[i][j] == f[i + 1][j + 1] + w) { o.add(x.key.length() >= y.key.length() ? x.who == '-' && y.who != '-' ? new Line(x.text, y.who) : x : y.who == '-' ? new Line(y.text, x.who) : y); i++; j++; }
            else if (f[i + 1][j] >= f[i][j + 1]) o.add(all.get(i++)); else o.add(look.get(j++));
        }
        while (i < a) o.add(all.get(i++)); while (j < b) o.add(look.get(j++));
        all.clear(); all.addAll(o); return true;
    }

    /** Cuts a long chat between lines. */
    static List<String[]> split(String text, String roles, int max) {
        List<String[]> o = new ArrayList<>(); String[] l = text.split("\n"); int i = 0;
        while (i < l.length) {
            StringBuilder t = new StringBuilder(), r = new StringBuilder(); int z = i;
            while (z < l.length && (z == i || t.length() + l[z].length() + 1 <= max)) {
                if (t.length() > 0) t.append('\n');
                t.append(l[z].length() > max ? l[z].substring(0, max) : l[z]); r.append(roles.charAt(z)); z++;
            }
            o.add(new String[] { t.toString(), r.toString() });
            if (z >= l.length) break;
            int back = z, n = 0; while (back - 1 > i && n < 300 && l[back - 1].length() < max / 4) n += l[--back].length();
            i = back;
        }
        return o;
    }

    /** Text and names for one packet: one letter for each line. */
    static String[] pack(List<Line> l) {
        StringBuilder t = new StringBuilder(), r = new StringBuilder();
        for (Line x : l) for (String s : x.text.replace("\r", "").split("\n")) { if (s.trim().isEmpty()) continue; if (r.length() > 0) t.append('\n'); t.append(s.trim()); r.append(x.who); }
        return new String[] { t.toString(), r.toString() };
    }
}
