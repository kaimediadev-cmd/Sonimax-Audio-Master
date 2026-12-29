package com.sonimax.awbstudio;

import android.Manifest;
import android.annotation.SuppressLint;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.webkit.JavascriptInterface;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;

import androidx.appcompat.app.AppCompatActivity;
import androidx.core.app.ActivityCompat;
import androidx.core.content.ContextCompat;
import androidx.webkit.WebViewAssetLoader;

import java.util.HashMap;

public class MainActivity extends AppCompatActivity {
    private static final String ACTION_USB_PERMISSION = "com.sonimax.awbstudio.USB_PERMISSION";
    private static final int VID_AT2862 = 0x1234;
    private static final int PID_AT2862 = 0x1229;
    private static final int REQ_FILE_CHOOSER = 1001;

    private WebView webView;
    private UsbManager usbManager;
    private UsbDeviceConnection usbConn;
    private UsbInterface usbIface;
    private UsbEndpoint epIn, epOut;
    private volatile boolean reading = false;
    private ValueCallback<Uri[]> filePathCallback;

    private final BroadcastReceiver usbReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (ACTION_USB_PERMISSION.equals(intent.getAction())) {
                UsbDevice dev = intent.getParcelableExtra(UsbManager.EXTRA_DEVICE);
                if (intent.getBooleanExtra(UsbManager.EXTRA_PERMISSION_GRANTED, false) && dev != null) {
                    if (openUsbHidDevice(dev)) {
                        runOnUiThread(() -> webView.evaluateJavascript("window.onAndroidUsbReady && window.onAndroidUsbReady()", null));
                    }
                }
            }
        }
    };

    @SuppressLint({"SetJavaScriptEnabled", "UnspecifiedRegisterReceiverFlag"})
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(Color.parseColor("#070d16"));
        getWindow().setNavigationBarColor(Color.parseColor("#060b13"));

        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            ActivityCompat.requestPermissions(this, new String[]{Manifest.permission.RECORD_AUDIO}, 101);
        }

        usbManager = (UsbManager) getSystemService(Context.USB_SERVICE);
        IntentFilter filter = new IntentFilter(ACTION_USB_PERMISSION);
        if (Build.VERSION.SDK_INT >= 33) {
            registerReceiver(usbReceiver, filter, Context.RECEIVER_NOT_EXPORTED);
        } else {
            registerReceiver(usbReceiver, filter);
        }

        webView = new WebView(this);
        webView.setBackgroundColor(Color.parseColor("#070d16"));
        setContentView(webView);

        WebSettings ws = webView.getSettings();
        ws.setJavaScriptEnabled(true);
        ws.setDomStorageEnabled(true);
        ws.setMediaPlaybackRequiresUserGesture(false);
        ws.setAllowFileAccess(true);

        final WebViewAssetLoader assetLoader = new WebViewAssetLoader.Builder()
                .addPathHandler("/assets/", new WebViewAssetLoader.AssetsPathHandler(this))
                .build();

        webView.setWebViewClient(new WebViewClient() {
            @Override
            public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                return assetLoader.shouldInterceptRequest(request.getUrl());
            }
        });

        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public void onPermissionRequest(final PermissionRequest request) {
                runOnUiThread(() -> request.grant(request.getResources()));
            }

            @Override
            public boolean onShowFileChooser(WebView wv, ValueCallback<Uri[]> cb, FileChooserParams params) {
                filePathCallback = cb;
                Intent intent = params.createIntent();
                try {
                    startActivityForResult(intent, REQ_FILE_CHOOSER);
                } catch (Exception e) {
                    filePathCallback = null;
                    return false;
                }
                return true;
            }
        });

        webView.addJavascriptInterface(new AndroidUsbBridge(), "AndroidUsbHid");
        // Runs 100% OFFLINE with full HTTPS origin for Phone Microphone & Native UsbManager HID!
        webView.loadUrl("https://appassets.androidplatform.net/assets/index.html");
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_FILE_CHOOSER && filePathCallback != null) {
            Uri[] uris = WebChromeClient.FileChooserParams.parseResult(res, data);
            filePathCallback.onReceiveValue(uris);
            filePathCallback = null;
        }
    }

    private UsbDevice findAt2862Device() {
        HashMap<String, UsbDevice> map = usbManager.getDeviceList();
        for (UsbDevice d : map.values()) {
            if (d.getVendorId() == VID_AT2862 && d.getProductId() == PID_AT2862) return d;
        }
        return null;
    }

    private synchronized boolean openUsbHidDevice(UsbDevice dev) {
        closeUsbHidDevice();
        UsbInterface hidIf = null;
        for (int i = 0; i < dev.getInterfaceCount(); i++) {
            UsbInterface itf = dev.getInterface(i);
            if (itf.getInterfaceClass() == UsbConstants.USB_CLASS_HID) {
                hidIf = itf;
                break;
            }
        }
        if (hidIf == null && dev.getInterfaceCount() > 0) {
            hidIf = dev.getInterface(dev.getInterfaceCount() - 1);
        }
        if (hidIf == null) return false;

        UsbDeviceConnection conn = usbManager.openDevice(dev);
        if (conn == null) return false;
        // force = true detaches kernel HID driver cleanly on Android!
        if (!conn.claimInterface(hidIf, true)) {
            conn.close();
            return false;
        }

        UsbEndpoint inE = null, outE = null;
        for (int i = 0; i < hidIf.getEndpointCount(); i++) {
            UsbEndpoint ep = hidIf.getEndpoint(i);
            if (ep.getDirection() == UsbConstants.USB_DIR_IN && inE == null) inE = ep;
            else if (ep.getDirection() == UsbConstants.USB_DIR_OUT && outE == null) outE = ep;
        }
        if (inE == null) {
            conn.releaseInterface(hidIf);
            conn.close();
            return false;
        }

        usbConn = conn;
        usbIface = hidIf;
        epIn = inE;
        epOut = outE;
        reading = true;

        new Thread(() -> {
            byte[] buf = new byte[64];
            while (reading && usbConn != null) {
                int len = usbConn.bulkTransfer(epIn, buf, buf.length, 200);
                if (len > 0) {
                    StringBuilder sb = new StringBuilder(len * 2);
                    for (int i = 0; i < len; i++) sb.append(String.format("%02x", buf[i] & 0xFF));
                    final String hex = sb.toString();
                    runOnUiThread(() -> webView.evaluateJavascript("window.onAndroidHidChunk && window.onAndroidHidChunk('" + hex + "')", null));
                }
            }
        }, "AT2862-HID-Reader").start();

        return true;
    }

    private synchronized void closeUsbHidDevice() {
        reading = false;
        if (usbConn != null) {
            try { if (usbIface != null) usbConn.releaseInterface(usbIface); } catch (Exception ignored) {}
            try { usbConn.close(); } catch (Exception ignored) {}
            usbConn = null;
            usbIface = null;
            epIn = null;
            epOut = null;
        }
    }

    @Override
    protected void onDestroy() {
        closeUsbHidDevice();
        try { unregisterReceiver(usbReceiver); } catch (Exception ignored) {}
        super.onDestroy();
    }

    private class AndroidUsbBridge {
        @JavascriptInterface
        public String connect() {
            UsbDevice dev = findAt2862Device();
            if (dev == null) return "Không thấy mạch AT2862E (VID 1234:1229)! Hãy kiểm tra cáp OTG & bật nguồn loa.";
            if (!usbManager.hasPermission(dev)) {
                int flags = (Build.VERSION.SDK_INT >= 31) ? PendingIntent.FLAG_MUTABLE : 0;
                PendingIntent pi = PendingIntent.getBroadcast(MainActivity.this, 0, new Intent(ACTION_USB_PERMISSION), flags);
                usbManager.requestPermission(dev, pi);
                return "⏳ Đang xin quyền USB OTG — Hãy bấm [OK / Cho phép] trên màn hình!";
            }
            return openUsbHidDevice(dev) ? "OK: Đã kết nối AT2862E HID!" : "Lỗi không mở được Interface HID trên AT2862E!";
        }

        @JavascriptInterface
        public void sendChunk(String hex) {
            if (usbConn == null || hex == null || hex.length() < 2) return;
            int n = hex.length() / 2;
            byte[] data = new byte[n];
            for (int i = 0; i < n; i++) data[i] = (byte) Integer.parseInt(hex.substring(i * 2, i * 2 + 2), 16);
            if (epOut != null) {
                usbConn.bulkTransfer(epOut, data, data.length, 250);
            } else if (usbIface != null) {
                // HID Class SET_REPORT (Output Report 0) fallback
                usbConn.controlTransfer(0x21, 0x09, 0x0200, usbIface.getId(), data, data.length, 250);
            }
        }

        @JavascriptInterface
        public void disconnect() {
            closeUsbHidDevice();
        }
    }
}
