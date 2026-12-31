package com.yijitong.campus;

import android.Manifest;
import android.app.NotificationManager;
import android.content.*;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import com.getcapacitor.*;
import com.getcapacitor.annotation.*;
import org.json.*;
import java.util.*;

@CapacitorPlugin(name = "CampusReminders", permissions = {
    @Permission(alias = "notifications", strings = { Manifest.permission.POST_NOTIFICATIONS })
})
public class ReminderPlugin extends Plugin {
    @Override protected void handleOnResume() { ReminderReceiver.foreground = true; }
    @Override protected void handleOnPause() { ReminderReceiver.foreground = false; }

    @PluginMethod
    public void status(PluginCall call) {
        JSObject result = new JSObject();
        result.put("enabled", ReminderReceiver.enabled(getContext()));
        result.put("exact", ReminderReceiver.exact(getContext()));
        call.resolve(result);
    }

    @PluginMethod
    public void allow(PluginCall call) {
        if (Build.VERSION.SDK_INT >= 33 && getPermissionState("notifications") != PermissionState.GRANTED) {
            requestPermissionForAlias("notifications", call, "afterPermission");
        } else status(call);
    }

    @PermissionCallback
    private void afterPermission(PluginCall call) { status(call); }

    @PluginMethod
    public void settings(PluginCall call) {
        String name = getContext().getPackageName();
        Uri uri = Uri.parse("package:" + name);
        Intent intent = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, uri);
        if (call.getBoolean("exact", false) && Build.VERSION.SDK_INT >= 31) {
            intent = new Intent(Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, uri);
        } else if (Build.VERSION.SDK_INT >= 26) {
            intent = new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, name);
        }
        try {
            getActivity().startActivity(intent);
            call.resolve();
        } catch (RuntimeException e) { call.reject("请在系统设置中打开一济通的权限管理"); }
    }

    @PluginMethod
    public void account(PluginCall call) {
        synchronized (ReminderReceiver.class) {
            Context c = getContext();
            SharedPreferences prefs = ReminderReceiver.store(c);
            String user = call.getString("user", "");
            if (!user.equals(prefs.getString("user", ""))) {
                prefs.edit().clear().putString("user", user).commit();
                c.getSystemService(NotificationManager.class).cancelAll();
                try { ReminderReceiver.schedule(c, new JSONArray()); }
                catch (JSONException e) { call.reject("清理旧提醒失败"); return; }
            }
            call.resolve();
        }
    }

    @PluginMethod public void sync(PluginCall call) { update(call, false); }
    @PluginMethod public void test(PluginCall call) { update(call, true); }

    private void update(PluginCall call, boolean test) {
        synchronized (ReminderReceiver.class) {
            Context c = getContext();
            SharedPreferences prefs = ReminderReceiver.store(c);
            String user = prefs.getString("user", "");
            if (user.isEmpty() || !user.equals(call.getString("user"))) {
                call.reject("提醒账号已切换");
                return;
            }
            try {
                JSONArray jobs = new JSONArray();
                JSONArray old = new JSONArray(prefs.getString("jobs", "[]"));
                for (int i = 0; i < old.length(); i++) {
                    JSONObject job = old.getJSONObject(i);
                    if (test != ReminderReceiver.TEST.equals(job.getString("key"))) jobs.put(job);
                }
                Set<String> sent = new HashSet<>(prefs.getStringSet("sent", Collections.emptySet()));
                if (test) {
                    if (!ReminderReceiver.enabled(c)) { call.reject("请先开启通知权限"); return; }
                    jobs.put(new JSONObject().put("key", ReminderReceiver.TEST)
                        .put("at", System.currentTimeMillis() + 60000)
                        .put("title", "一济通 · 测试提醒").put("body", "手机通知已成功送达"));
                } else {
                    JSONArray items = call.getArray("items");
                    Set<String> keys = new HashSet<>();
                    long cutoff = call.getData().getLong("cutoff");
                    Set<String> scheduled = new HashSet<>();
                    for (int i = 0; i < old.length(); i++) scheduled.add(old.getJSONObject(i).getString("key"));
                    for (int i = 0; i < items.length(); i++) {
                        JSONObject job = items.getJSONObject(i);
                        String key = job.getString("key");
                        boolean keepDue = !ReminderReceiver.foreground && scheduled.contains(key);
                        if (keys.add(key) && !sent.contains(key) && (keepDue || job.getLong("at") > cutoff)) jobs.put(job);
                    }
                    sent.retainAll(keys);
                }
                prefs.edit().putString("jobs", jobs.toString()).putStringSet("sent", sent).commit();
                ReminderReceiver.schedule(c, jobs);
                JSObject result = new JSObject();
                result.put("sent", new JSONArray(sent));
                result.put("enabled", ReminderReceiver.enabled(c));
                result.put("exact", ReminderReceiver.exact(c));
                call.resolve(result);
            } catch (JSONException | RuntimeException e) { call.reject("手机提醒安排失败", e); }
        }
    }

    @Override
    protected void handleOnNewIntent(Intent intent) {
        String action = intent.getAction();
        if (action == null || !action.startsWith("campus.reminder.")) return;
        String path = intent.getStringExtra("reminderPath");
        String user = intent.getStringExtra("reminderUser");
        if (path == null || !path.matches("/courses/timetable|/todos/[0-9a-fA-F-]{36}") ||
            !ReminderReceiver.store(getContext()).getString("user", "").equals(user)) return;
        JSObject data = new JSObject();
        data.put("user", user);
        data.put("path", path);
        notifyListeners("openReminder", data, true);
    }
}
