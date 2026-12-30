package com.yijitong.campus;

import android.app.*;
import android.content.*;
import android.os.Build;
import android.util.Log;
import androidx.core.app.NotificationCompat;
import org.json.*;
import java.util.*;

// One alarm for the nearest deadline. The receiver runs even without a WebView.
public final class ReminderReceiver extends BroadcastReceiver {
    static final String CHANNEL = "campus_reminders";
    static final String TEST = "test";
    static volatile boolean foreground;

    static SharedPreferences store(Context c) {
        return c.getSharedPreferences("reminders", Context.MODE_PRIVATE);
    }

    static boolean enabled(Context c) {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel channel = new NotificationChannel(CHANNEL, "课程与待办提醒", NotificationManager.IMPORTANCE_HIGH);
            channel.enableVibration(true);
            nm.createNotificationChannel(channel);
            if (nm.getNotificationChannel(CHANNEL).getImportance() == NotificationManager.IMPORTANCE_NONE) return false;
        }
        return nm.areNotificationsEnabled();
    }

    static boolean exact(Context c) {
        return Build.VERSION.SDK_INT < 31 || c.getSystemService(AlarmManager.class).canScheduleExactAlarms();
    }

    static void schedule(Context c, JSONArray jobs) throws JSONException {
        AlarmManager alarms = c.getSystemService(AlarmManager.class);
        PendingIntent pending = PendingIntent.getBroadcast(c, 0, new Intent(c, ReminderReceiver.class), PendingIntent.FLAG_IMMUTABLE);
        if (jobs.length() == 0 || !enabled(c)) {
            alarms.cancel(pending);
            return;
        }
        long at = Long.MAX_VALUE;
        for (int i = 0; i < jobs.length(); i++) at = Math.min(at, jobs.getJSONObject(i).getLong("at"));
        if (exact(c)) {
            try {
                alarms.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, pending);
                return;
            } catch (SecurityException ignored) {
                // Permission may change between checking and scheduling.
            }
        }
        alarms.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, pending);
    }

    private static void post(Context c, JSONObject job) throws JSONException {
        String key = job.getString("key");
        Intent open = new Intent(c, MainActivity.class)
            .setAction("campus.reminder." + key)
            .putExtra("reminderUser", store(c).getString("user", ""))
            .putExtra("reminderPath", job.optString("path"))
            .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        PendingIntent click = PendingIntent.getActivity(c, 0, open, PendingIntent.FLAG_IMMUTABLE);
        Notification notification = new NotificationCompat.Builder(c, CHANNEL)
            .setSmallIcon(R.drawable.ic_reminder)
            .setContentTitle(job.getString("title"))
            .setContentText(job.getString("body"))
            .setStyle(new NotificationCompat.BigTextStyle().bigText(job.getString("body")))
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setDefaults(Notification.DEFAULT_ALL)
            .setContentIntent(click).setAutoCancel(true).build();
        c.getSystemService(NotificationManager.class).notify(key, 1, notification);
    }

    @Override
    public void onReceive(Context c, Intent intent) {
        synchronized (ReminderReceiver.class) {
            try {
                SharedPreferences prefs = store(c);
                JSONArray jobs = new JSONArray(prefs.getString("jobs", "[]"));
                JSONArray future = new JSONArray();
                Set<String> sent = new HashSet<>(prefs.getStringSet("sent", Collections.emptySet()));
                long now = System.currentTimeMillis();
                for (int i = 0; i < jobs.length(); i++) {
                    JSONObject job = jobs.getJSONObject(i);
                    String key = job.getString("key");
                    long at = job.getLong("at");
                    if (at > now) {
                        future.put(job);
                    } else if (foreground && !TEST.equals(key) && !job.has("grace") && now - at < 5000) {
                        // Allow the WebView to claim this delivery. A cold or stalled WebView
                        // must not swallow an alarm just because the activity is visible.
                        future.put(job.put("grace", true).put("at", at + 5000));
                    } else if (now - at <= 900000 && enabled(c) && !sent.contains(key)) {
                        post(c, job);
                        if (!TEST.equals(key)) sent.add(key);
                    }
                }
                prefs.edit().putString("jobs", future.toString()).putStringSet("sent", sent).commit();
                schedule(c, future);
            } catch (JSONException | RuntimeException e) {
                Log.e("Reminders", "Could not restore reminder alarm", e);
            }
        }
    }
}
