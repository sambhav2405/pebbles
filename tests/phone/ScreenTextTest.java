package app.pebbles.usbinbox;
import java.util.*;
public final class ScreenTextTest {
    static int bad = 0;
    static void check(String n, boolean g) { System.out.println((g ? "PASS " : "FAIL ") + n); if (!g) bad++; }
    static List<ScreenText.Line> l(String... s) { List<ScreenText.Line> o = new ArrayList<>(); for (String x : s) o.add(new ScreenText.Line(x.substring(2), x.charAt(0))); return o; }
    static String show(List<ScreenText.Line> l) { StringBuilder b = new StringBuilder(); for (ScreenText.Line x : l) b.append(x.who).append(' ').append(x.text).append('|'); return b.toString(); }
    public static void main(String[] a) {
        String A1 = "a You need tyre levers, a rubber patch, glue and a small pump for this job.", A2 = "a Put one large patch over both holes when they are close to each other.";
        List<ScreenText.Line> all = l("u Puncture?", "a You need tyre levers, a rubber");
        check("an answer that grows is one line", ScreenText.merge(all, l("u Puncture?", A1)) && show(all).equals("u Puncture?|" + A1 + "|"));
        check("short answers stay, also twice", ScreenText.merge(all, l(A1, "u yes", A2, "u yes")) && show(all).equals("u Puncture?|" + A1 + "|u yes|" + A2 + "|u yes|"));
        check("scrolling up adds in front", ScreenText.merge(all, l("u Hello there", "a Hi", "u Puncture?", A1)) && show(all).startsWith("u Hello there|a Hi|u Puncture?|"));
        String was = show(all); check("another chat is not mixed in", !ScreenText.merge(all, l("u Name a novel", "a The Guide by R. K. Narayan is a fine place to begin.")) && show(all).equals(was));
        check("a start page is no chat", !ScreenText.isChat(l("a Write my goals for the year", "a Find mythic fantasy novels"), true) && ScreenText.isStart("Ready when you are") && ScreenText.isStart("Hi Asha, what's on your mind?"));
        check("a list of old chats is no chat", !ScreenText.isChat(l("a Computer Networks Study Guide", "a Dark Wallpaper Recommendations", "a Cloud Computing Essentials"), false));
        check("a chat is a chat", ScreenText.isChat(l("u ok", "a You are welcome, ask me more"), false));
        check("words of the app are left out", ScreenText.isApp("Gemini is AI and can make mistakes.") && ScreenText.isApp("Copy") && !ScreenText.isApp("समय") && !ScreenText.isApp("yes"));
        check("right bubble is the person, left edge the AI", ScreenText.who(300, 1160, 1220) == 'u' && ScreenText.who(48, 1170, 1220) == 'a' && ScreenText.who(150, 1170, 1220) == '-');
        String[] p = ScreenText.pack(l("u one\n\ntwo", "a three")); check("each line has its name", p[0].equals("one\ntwo\nthree") && p[1].equals("uua"));
        StringBuilder t = new StringBuilder(), r = new StringBuilder(); for (int i = 0; i < 200; i++) { if (i > 0) t.append('\n'); t.append("line number " + i + " with some more words in it"); r.append(i % 2 == 0 ? 'u' : 'a'); }
        List<String[]> cut = ScreenText.split(t.toString(), r.toString(), 3000); boolean fits = true; for (String[] x : cut) fits &= x[0].length() <= 3000 && x[0].split("\n").length == x[1].length();
        String[] one = cut.get(0)[0].split("\n"); check("a long chat is cut between lines and the parts overlap", fits && cut.size() > 2 && cut.get(1)[0].contains(one[one.length - 1]) && cut.get(cut.size() - 1)[0].endsWith("line number 199 with some more words in it"));
        System.exit(bad > 0 ? 1 : 0);
    }
}
