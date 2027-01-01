package org.orbireach.mobile;

import static org.orbireach.mobile.MobileVisualPalette.*;

public final class MobileVisualPaletteProbe {
    private static double linear(int component) {
        double value = component / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.pow((value + 0.055) / 1.055, 2.4);
    }

    private static double luminance(int color) {
        return 0.2126 * linear((color >>> 16) & 255)
                + 0.7152 * linear((color >>> 8) & 255)
                + 0.0722 * linear(color & 255);
    }

    private static void contrast(int foreground, int background) {
        double first = luminance(foreground);
        double second = luminance(background);
        double ratio = (Math.max(first, second) + 0.05) / (Math.min(first, second) + 0.05);
        if (ratio < 4.5) throw new AssertionError("Text contrast below 4.5:1: " + ratio);
    }

    public static void main(String[] args) {
        contrast(INK, SURFACE);
        contrast(INK, PAGE);
        contrast(MUTED, SURFACE);
        contrast(MUTED, PAGE);
        contrast(SURFACE, BLUE);
        contrast(DISABLED_TEXT, DISABLED_FILL);
        contrast(DANGER, DANGER_FILL);
        if (TOUCH_MIN < 48 || SPACE < 8) throw new AssertionError("Touch target or spacing");
        System.out.println("PASS 7 contrast pairs and touch target/spacing");
    }
}
