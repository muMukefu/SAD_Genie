package com.yijitong.campus;

import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    @Override
    protected void onCreate(android.os.Bundle state) {
        registerPlugin(ReminderPlugin.class);
        super.onCreate(state);
    }
}
