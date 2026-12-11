package com.top.thankful.watermark.nativeui;

import android.app.Activity;
import com.alipay.sdk.app.PayTask;
import java.util.Map;

public final class AlipayBridge {
    private static final String SEPARATOR = "\u001f";

    private AlipayBridge() {
    }

    public static String payV2(Activity activity, String orderInfo) {
        if (activity == null || orderInfo == null || orderInfo.trim().isEmpty()) {
            return "INVALID_ORDER" + SEPARATOR + "支付宝订单信息为空";
        }
        PayTask task = new PayTask(activity);
        Map<String, String> values = task.payV2(orderInfo, true);
        if (values == null) {
            return null;
        }
        String status = values.get("resultStatus");
        String memo = values.get("memo");
        if (status == null || status.trim().isEmpty()) {
            status = "UNKNOWN";
        }
        if (memo == null) {
            memo = "";
        }
        return status + SEPARATOR + memo;
    }
}
