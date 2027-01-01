package org.orbireach.mobile;

import static org.orbireach.mobile.MobileVisualPalette.*;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

/** 原生控件样式层；不承担连接、授权或应用状态判断。 */
final class MobileVisualTheme {
    enum Role { PRIMARY, SECONDARY, END }

    private final Context context;

    MobileVisualTheme(Context context) { this.context = context; }

    int dp(int size) {
        return Math.round(context.getResources().getDisplayMetrics().density * size);
    }

    TextView text(String value, int size, int color, boolean heading) {
        TextView view = new TextView(context);
        view.setText(value);
        view.setTextSize(size);
        view.setTextColor(color);
        view.setPadding(0, dp(SPACE), 0, dp(SPACE));
        if (heading) view.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return view;
    }

    LinearLayout card(LinearLayout parent) {
        LinearLayout card = new LinearLayout(context);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setPadding(dp(16), dp(SPACE), dp(16), dp(12));
        card.setBackground(shape(SURFACE, OUTLINE));
        parent.addView(card, rowLayout());
        return card;
    }

    Button button(LinearLayout parent, String label, Runnable action, Role role) {
        Button button = new Button(context);
        button.setText(label);
        button.setAllCaps(false);
        button.setTextSize(15);
        button.setMinHeight(dp(TOUCH_MIN));
        button.setMinimumHeight(dp(TOUCH_MIN));
        button.setPadding(dp(12), dp(10), dp(12), dp(10));
        button.setBackgroundTintList(null);
        button.setBackground(background(role));
        button.setTextColor(textColors(role));
        button.setOnClickListener(ignored -> action.run());
        parent.addView(button, rowLayout());
        return button;
    }

    private LinearLayout.LayoutParams rowLayout() {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        params.topMargin = dp(SPACE);
        return params;
    }

    private RippleDrawable background(Role role) {
        int fill = role == Role.PRIMARY ? BLUE : role == Role.END ? DANGER_FILL : SURFACE;
        int border = role == Role.PRIMARY ? BLUE : role == Role.END ? DANGER : OUTLINE;
        StateListDrawable states = new StateListDrawable();
        states.addState(new int[]{-android.R.attr.state_enabled}, shape(DISABLED_FILL, OUTLINE));
        states.addState(new int[]{android.R.attr.state_focused}, shape(fill, INK));
        states.addState(new int[0], shape(fill, border));
        return new RippleDrawable(ColorStateList.valueOf(RIPPLE), states, null);
    }

    private ColorStateList textColors(Role role) {
        int active = role == Role.PRIMARY ? SURFACE : role == Role.END ? DANGER : INK;
        int[][] states = {{-android.R.attr.state_enabled}, {}};
        return new ColorStateList(states, new int[]{DISABLED_TEXT, active});
    }

    private GradientDrawable shape(int fill, int border) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(fill);
        drawable.setCornerRadius(dp(RADIUS));
        drawable.setStroke(dp(1), border);
        return drawable;
    }
}
