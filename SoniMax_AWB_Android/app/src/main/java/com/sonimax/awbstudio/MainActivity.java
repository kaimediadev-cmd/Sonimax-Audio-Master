package com.sonimax.awbstudio;

import android.Manifest;
import android.annotation.SuppressLint;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;
import android.media.AudioDeviceInfo;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Debug;
import android.provider.Settings;
import android.util.Base64;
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

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.HashMap;

import javax.crypto.Cipher;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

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

    // Native Built-in Mic (bypasses Android USB Audio OTG routing automatically!)
    private AudioRecord audioRecord;
    private volatile boolean micRunning = false;

    // SoniMax Shield: Native License & In-Memory AES-256 Decrypted Payload
    private static final String AUTH_API_URL = "https://sonimax-auth-api.kaimedia-dev.workers.dev/";
    private static final String PREF_NAME = "sm_shield_vault";
    private volatile boolean licenseVerified = false;
    private volatile byte[] decryptedStudioBytes = null;
    private volatile String activePartnerName = "";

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

        WebView.setWebContentsDebuggingEnabled(false);
        webView = new WebView(this);
        webView.setBackgroundColor(Color.parseColor("#070d16"));
        setContentView(webView);

        WebSettings ws = webView.getSettings();
        ws.setJavaScriptEnabled(true);
        ws.setDomStorageEnabled(true);
        ws.setMediaPlaybackRequiresUserGesture(false);
        ws.setAllowFileAccess(false);
        ws.setUseWideViewPort(true);
        ws.setLoadWithOverviewMode(true);
        ws.setBuiltInZoomControls(true);
        ws.setDisplayZoomControls(false);
        ws.setCacheMode(WebSettings.LOAD_NO_CACHE);

        final WebViewAssetLoader assetLoader = new WebViewAssetLoader.Builder()
                .addPathHandler("/assets/", new WebViewAssetLoader.AssetsPathHandler(this))
                .build();

        webView.setWebViewClient(new WebViewClient() {
            @Override
            public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                Uri uri = request.getUrl();
                String path = uri.getPath();
                if ("/secure/gate.html".equals(path)) {
                    byte[] gate = buildGateHtml().getBytes(StandardCharsets.UTF_8);
                    return new WebResourceResponse("text/html", "UTF-8", new ByteArrayInputStream(gate));
                }
                if ("/secure/studio.html".equals(path)) {
                    if (licenseVerified && decryptedStudioBytes != null && !Debug.isDebuggerConnected() && "com.sonimax.awbstudio".equals(getPackageName())) {
                        return new WebResourceResponse("text/html", "UTF-8", new ByteArrayInputStream(decryptedStudioBytes));
                    }
                    byte[] denied = "<html><body style='background:#050a12;color:#f87171;font-family:sans-serif;padding:40px;text-align:center'><h2>403 - SONIMAX SHIELD LOCKED</h2></body></html>".getBytes(StandardCharsets.UTF_8);
                    return new WebResourceResponse("text/html", "UTF-8", new ByteArrayInputStream(denied));
                }
                if (path != null && path.contains("dsp_core.bin")) {
                    return new WebResourceResponse("text/plain", "UTF-8", new ByteArrayInputStream(new byte[0]));
                }
                return assetLoader.shouldInterceptRequest(uri);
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
                if (params.getMode() == FileChooserParams.MODE_OPEN_MULTIPLE) {
                    intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
                }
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
        webView.loadUrl("https://appassets.androidplatform.net/secure/gate.html");
    }

    private String getAndroidHwid() {
        try {
            @SuppressLint("HardwareIds")
            String aid = Settings.Secure.getString(getContentResolver(), Settings.Secure.ANDROID_ID);
            if (aid == null) aid = "UNKNOWN";
            String raw = aid + "|" + Build.BRAND + "|" + Build.MODEL + "|" + Build.HARDWARE + "|SM2026";
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            byte[] dig = md.digest(raw.getBytes(StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder("SM-AND-");
            for (int i = 0; i < 6; i++) sb.append(String.format("%02X", dig[i] & 0xFF));
            return sb.toString();
        } catch (Exception e) {
            return "SM-AND-FALLBACK";
        }
    }

    private byte[] deriveAesKey() throws Exception {
        byte[] a = new byte[]{
            (byte)0x53,(byte)0x6F,(byte)0x6E,(byte)0x69,(byte)0x4D,(byte)0x61,(byte)0x78,(byte)0x21,
            (byte)0x41,(byte)0x57,(byte)0x42,(byte)0x5F,(byte)0x32,(byte)0x30,(byte)0x32,(byte)0x36,
            (byte)0x9A,(byte)0x7C,(byte)0xE1,(byte)0x44,(byte)0xB2,(byte)0x19,(byte)0x88,(byte)0x5D,
            (byte)0x3E,(byte)0xF0,(byte)0x12,(byte)0x6B,(byte)0xC4,(byte)0x27,(byte)0xA9,(byte)0x55
        };
        byte[] b = new byte[]{
            (byte)0x11,(byte)0x29,(byte)0x3B,(byte)0x4D,(byte)0x5F,(byte)0x71,(byte)0x83,(byte)0x95,
            (byte)0xA7,(byte)0xB9,(byte)0xCB,(byte)0xDD,(byte)0xEF,(byte)0x02,(byte)0x14,(byte)0x26,
            (byte)0x38,(byte)0x4A,(byte)0x5C,(byte)0x6E,(byte)0x70,(byte)0x82,(byte)0x94,(byte)0xA6,
            (byte)0xB8,(byte)0xCA,(byte)0xDC,(byte)0xEE,(byte)0x01,(byte)0x13,(byte)0x25,(byte)0x37
        };
        byte[] mix = new byte[32];
        for (int i = 0; i < 32; i++) mix[i] = (byte) (a[i] ^ b[i]);
        MessageDigest md = MessageDigest.getInstance("SHA-256");
        md.update(mix);
        md.update(getPackageName().getBytes(StandardCharsets.UTF_8));
        return md.digest();
    }

    private boolean decryptCoreToMemory() {
        try {
            if (Debug.isDebuggerConnected()) return false;
            if (!"com.sonimax.awbstudio".equals(getPackageName())) return false;
            InputStream is = getAssets().open("dsp_core.bin");
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = is.read(buf)) != -1) bos.write(buf, 0, n);
            is.close();
            byte[] enc = bos.toByteArray();
            if (enc.length < 32) return false;
            byte[] iv = new byte[16];
            System.arraycopy(enc, 0, iv, 0, 16);
            byte[] ct = new byte[enc.length - 16];
            System.arraycopy(enc, 16, ct, 0, ct.length);
            Cipher cipher = Cipher.getInstance("AES/CBC/PKCS5Padding");
            cipher.init(Cipher.DECRYPT_MODE, new SecretKeySpec(deriveAesKey(), "AES"), new IvParameterSpec(iv));
            decryptedStudioBytes = cipher.doFinal(ct);
            return decryptedStudioBytes != null && decryptedStudioBytes.length > 1024;
        } catch (Exception e) {
            decryptedStudioBytes = null;
            return false;
        }
    }

    private String xorEncode(String s) {
        byte[] data = s.getBytes(StandardCharsets.UTF_8);
        byte[] out = new byte[data.length];
        for (int i = 0; i < data.length; i++) out[i] = (byte) (data[i] ^ (0x5A + (i % 17)));
        return Base64.encodeToString(out, Base64.NO_WRAP);
    }

    private String xorDecode(String b64) {
        if (b64 == null || b64.isEmpty()) return "";
        try {
            byte[] data = Base64.decode(b64, Base64.NO_WRAP);
            byte[] out = new byte[data.length];
            for (int i = 0; i < data.length; i++) out[i] = (byte) (data[i] ^ (0x5A + (i % 17)));
            return new String(out, StandardCharsets.UTF_8);
        } catch (Exception e) { return ""; }
    }

    private String buildGateHtml() {
        SharedPreferences sp = getSharedPreferences(PREF_NAME, MODE_PRIVATE);
        String savedEmail = xorDecode(sp.getString("e", ""));
        String savedPass = xorDecode(sp.getString("p", ""));
        String hwid = getAndroidHwid();
        String escE = savedEmail.replace("\\", "\\\\").replace("'", "\\'").replace("<", "");
        String escP = savedPass.replace("\\", "\\\\").replace("'", "\\'").replace("<", "");
        return "<!DOCTYPE html><html lang='vi'><head><meta charset='UTF-8'>"
            + "<meta name='viewport' content='width=device-width,initial-scale=1.0,maximum-scale=1.0,user-scalable=no'>"
            + "<style>*{box-sizing:border-box;font-family:system-ui,-apple-system,sans-serif}body{margin:0;min-height:100vh;"
            + "background:radial-gradient(circle at 50% 20%,#0c203a,#050a12 75%);color:#e2e8f0;display:flex;align-items:center;"
            + "justify-content:center;padding:18px}.box{width:100%;max-width:400px;background:rgba(10,20,34,.96);"
            + "border:1px solid rgba(56,189,248,.42);border-radius:16px;padding:24px 20px;box-shadow:0 16px 46px rgba(0,0,0,.8)}"
            + "h2{margin:0 0 6px;font-size:18px;color:#38bdf8;text-align:center;letter-spacing:.5px}"
            + ".sub{margin:0 0 16px;font-size:12px;color:#94a3b8;text-align:center}"
            + ".hw{display:flex;align-items:center;justify-content:space-between;background:#040912;border:1px dashed rgba(56,189,248,.35);"
            + "border-radius:8px;padding:8px 10px;margin-bottom:14px;font-family:monospace;font-size:12px;color:#fbbf24}"
            + ".hw button{background:#1e293b;color:#e2e8f0;border:1px solid #334155;border-radius:6px;padding:5px 10px;font-size:11px;font-weight:700}"
            + "label{display:block;font-size:12px;color:#bae6fd;font-weight:700;margin:0 0 5px}"
            + "input{width:100%;padding:11px 12px;margin-bottom:12px;border-radius:9px;border:1px solid rgba(56,189,248,.34);"
            + "background:#060e1a;color:#f8fafc;font-size:14px;outline:none}input:focus{border-color:#22d3ee}"
            + ".btn{width:100%;padding:12px;border:none;border-radius:10px;background:linear-gradient(135deg,#0284c7,#0891b2);"
            + "color:#fff;font-size:14px;font-weight:800;letter-spacing:.4px}.btn:disabled{opacity:.55}"
            + ".err{display:none;background:rgba(153,27,27,.38);border:1px solid rgba(248,113,113,.6);color:#fecaca;"
            + "border-radius:9px;padding:10px;font-size:12.5px;margin-bottom:12px;white-space:pre-line}"
            + ".ft{margin-top:14px;font-size:11px;color:#64748b;text-align:center}</style></head><body>"
            + "<div class='box'><h2>🛡 SONIMAX AWB STUDIO</h2>"
            + "<p class='sub'>Bản quyền chính hãng • SoniMax Shield™ AES-256</p>"
            + "<div class='hw'><span>HWID: <b>" + hwid + "</b></span><button onclick=\"AndroidUsbHid.copyText('" + hwid + "');this.textContent='✓ Đã copy'\">📋 Copy</button></div>"
            + "<div id='err' class='err'></div>"
            + "<label>Gmail / Tài khoản bản quyền</label><input id='em' type='email' placeholder='example@gmail.com'>"
            + "<label>Mật khẩu</label><input id='pw' type='password' placeholder='••••••••'>"
            + "<button id='go' class='btn' onclick='doLogin()'>🔐 XÁC THỰC & MỞ KHÓA</button>"
            + "<div class='ft'>Yêu cầu kết nối mạng khi mở app để xác thực bản quyền</div></div>"
            + "<script>"
            + "document.getElementById('em').value='" + escE + "';document.getElementById('pw').value='" + escP + "';"
            + "function doLogin(){var e=document.getElementById('em').value.trim(),p=document.getElementById('pw').value.trim();"
            + "var b=document.getElementById('go'),er=document.getElementById('err');"
            + "if(!e||!p){er.textContent='Vui lòng nhập đầy đủ Gmail và Mật khẩu!';er.style.display='block';return;}"
            + "er.style.display='none';b.disabled=true;b.textContent='⏳ Đang xác thực với máy chủ SoniMax...';"
            + "AndroidUsbHid.login(e,p);}"
            + "window.onAuthResult=function(ok,msg){var b=document.getElementById('go'),er=document.getElementById('err');"
            + "if(ok){b.textContent='✅ Đang giải mã DSP Core...';location.replace('https://appassets.androidplatform.net/secure/studio.html');}"
            + "else{b.disabled=false;b.textContent='🔐 XÁC THỰC & MỞ KHÓA';er.textContent=msg;er.style.display='block';}};"
            + "if(document.getElementById('em').value&&document.getElementById('pw').value){setTimeout(doLogin,180);}"
            + "</script></body></html>";
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_FILE_CHOOSER && filePathCallback != null) {
            Uri[] uris = null;
            if (res == RESULT_OK && data != null) {
                ClipData clip = data.getClipData();
                if (clip != null && clip.getItemCount() > 0) {
                    uris = new Uri[clip.getItemCount()];
                    for (int i = 0; i < clip.getItemCount(); i++) uris[i] = clip.getItemAt(i).getUri();
                } else {
                    uris = WebChromeClient.FileChooserParams.parseResult(res, data);
                }
            }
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

    // ==================== NATIVE BUILT-IN PHONE MIC (FORCES TYPE_BUILTIN_MIC EVEN WITH OTG!) ====================
    @SuppressLint("MissingPermission")
    private synchronized String startNativeBuiltinMic() {
        stopNativeBuiltinMic();
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            ActivityCompat.requestPermissions(this, new String[]{Manifest.permission.RECORD_AUDIO}, 101);
            return "Vui lòng cấp quyền Micro rồi bấm Bật Mic lại!";
        }

        final int SR = 48000;
        final int FFT_N = 8192;
        final int HOP = 2048; // ~42ms per update (~20 FPS)
        int minBuf = AudioRecord.getMinBufferSize(SR, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        int bufBytes = Math.max(minBuf, HOP * 4);

        AudioRecord rec = null;
        try {
            rec = new AudioRecord(MediaRecorder.AudioSource.MIC, SR, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, bufBytes);
        } catch (Exception e) {
            return "Lỗi khởi tạo AudioRecord: " + e.getMessage();
        }
        if (rec.getState() != AudioRecord.STATE_INITIALIZED) {
            return "Không khởi tạo được Micro điện thoại!";
        }

        // CRITICAL: Force Android to use the phone's BUILT-IN MIC even when OTG USB Audio (VID 1234:1229) is connected!
        AudioManager am = (AudioManager) getSystemService(Context.AUDIO_SERVICE);
        if (am != null) {
            AudioDeviceInfo[] inputs = am.getDevices(AudioManager.GET_DEVICES_INPUTS);
            for (AudioDeviceInfo dev : inputs) {
                if (dev.getType() == AudioDeviceInfo.TYPE_BUILTIN_MIC) {
                    rec.setPreferredDevice(dev);
                    break;
                }
            }
        }

        audioRecord = rec;
        micRunning = true;
        rec.startRecording();

        new Thread(() -> {
            short[] hopBuf = new short[HOP];
            double[] ring = new double[FFT_N];
            double[] hann = new double[FFT_N];
            for (int i = 0; i < FFT_N; i++) hann[i] = 0.5 * (1.0 - Math.cos(2.0 * Math.PI * i / (FFT_N - 1)));
            double[] re = new double[FFT_N];
            double[] im = new double[FFT_N];
            final int outBins = 2800; // Covers 0 .. 16,400 Hz at 48kHz / 8192 FFT!
            byte[] packed = new byte[outBins];
            int ringPos = 0;
            final double norm = 2.0 / (FFT_N * 0.5);

            while (micRunning && audioRecord != null) {
                int got = audioRecord.read(hopBuf, 0, HOP);
                if (got <= 0) continue;
                for (int i = 0; i < got; i++) {
                    ring[ringPos] = hopBuf[i] / 32768.0;
                    ringPos = (ringPos + 1) & (FFT_N - 1);
                }
                for (int i = 0; i < FFT_N; i++) {
                    re[i] = ring[(ringPos + i) & (FFT_N - 1)] * hann[i];
                    im[i] = 0.0;
                }
                fftRadix2(re, im);
                for (int i = 0; i < outBins; i++) {
                    double mag = Math.sqrt(re[i] * re[i] + im[i] * im[i]) * norm;
                    double db = 20.0 * Math.log10(Math.max(1e-8, mag));
                    int v = (int) Math.round(db + 160.0);
                    if (v < 0) v = 0; else if (v > 160) v = 160;
                    packed[i] = (byte) v;
                }
                final String b64 = Base64.encodeToString(packed, Base64.NO_WRAP);
                runOnUiThread(() -> webView.evaluateJavascript("window.onAndroidMicFft && window.onAndroidMicFft('" + b64 + "',48000,8192)", null));
            }
        }, "SoniMax-BuiltinMic-FFT").start();

        return "OK";
    }

    private synchronized void stopNativeBuiltinMic() {
        micRunning = false;
        if (audioRecord != null) {
            try { audioRecord.stop(); } catch (Exception ignored) {}
            try { audioRecord.release(); } catch (Exception ignored) {}
            audioRecord = null;
        }
    }

    private static void fftRadix2(double[] re, double[] im) {
        int n = re.length;
        int j = 0;
        for (int i = 1; i < n; i++) {
            int bit = n >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j) {
                double tr = re[i]; re[i] = re[j]; re[j] = tr;
                double ti = im[i]; im[i] = im[j]; im[j] = ti;
            }
        }
        for (int len = 2; len <= n; len <<= 1) {
            double ang = -2.0 * Math.PI / len;
            double wlenR = Math.cos(ang), wlenI = Math.sin(ang);
            for (int i = 0; i < n; i += len) {
                double wr = 1.0, wi = 0.0;
                int half = len >> 1;
                for (int k = 0; k < half; k++) {
                    int u = i + k, v = u + half;
                    double vr = re[v] * wr - im[v] * wi;
                    double vi = re[v] * wi + im[v] * wr;
                    re[v] = re[u] - vr; im[v] = im[u] - vi;
                    re[u] += vr;       im[u] += vi;
                    double nwr = wr * wlenR - wi * wlenI;
                    wi = wr * wlenI + wi * wlenR;
                    wr = nwr;
                }
            }
        }
    }

    @Override
    protected void onDestroy() {
        stopNativeBuiltinMic();
        closeUsbHidDevice();
        try { unregisterReceiver(usbReceiver); } catch (Exception ignored) {}
        super.onDestroy();
    }

    private class AndroidUsbBridge {
        @JavascriptInterface
        public boolean isLicensed() {
            return licenseVerified && decryptedStudioBytes != null;
        }

        @JavascriptInterface
        public String getHwid() {
            return getAndroidHwid();
        }

        @JavascriptInterface
        public void copyText(String txt) {
            runOnUiThread(() -> {
                ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                if (cm != null) cm.setPrimaryClip(ClipData.newPlainText("HWID", txt));
            });
        }

        @JavascriptInterface
        public void login(final String email, final String pass) {
            new Thread(() -> {
                try {
                    String hwid = getAndroidHwid();
                    String q = AUTH_API_URL + "?action=login"
                            + "&email=" + URLEncoder.encode(email, "UTF-8")
                            + "&password=" + URLEncoder.encode(pass, "UTF-8")
                            + "&hwid=" + URLEncoder.encode(hwid, "UTF-8");
                    HttpURLConnection conn = (HttpURLConnection) new URL(q).openConnection();
                    conn.setRequestMethod("GET");
                    conn.setConnectTimeout(10000);
                    conn.setReadTimeout(10000);
                    conn.setUseCaches(false);
                    int code = conn.getResponseCode();
                    InputStream is = (code >= 200 && code < 400) ? conn.getInputStream() : conn.getErrorStream();
                    BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8));
                    StringBuilder sb = new StringBuilder();
                    String line;
                    while ((line = br.readLine()) != null) sb.append(line);
                    br.close();
                    conn.disconnect();

                    JSONObject json = new JSONObject(sb.toString());
                    String status = json.optString("status", "error");
                    String msg = json.optString("message", "Lỗi xác thực bản quyền!");
                    if ("active".equals(status)) {
                        if (!decryptCoreToMemory()) {
                            postAuthResult(false, "Lỗi toàn vẹn ứng dụng (SoniMax Shield Tamper Check)!");
                            return;
                        }
                        licenseVerified = true;
                        activePartnerName = json.optString("partnerName", email);
                        getSharedPreferences(PREF_NAME, MODE_PRIVATE).edit()
                                .putString("e", xorEncode(email))
                                .putString("p", xorEncode(pass))
                                .apply();
                        postAuthResult(true, activePartnerName);
                    } else {
                        licenseVerified = false;
                        decryptedStudioBytes = null;
                        postAuthResult(false, msg);
                    }
                } catch (Exception e) {
                    licenseVerified = false;
                    decryptedStudioBytes = null;
                    postAuthResult(false, "Không thể kết nối máy chủ bản quyền SoniMax!\nVui lòng bật 4G/Wi-Fi và thử lại.");
                }
            }, "SoniMax-Auth").start();
        }

        private void postAuthResult(boolean ok, String msg) {
            String safe = JSONObject.quote(msg == null ? "" : msg);
            runOnUiThread(() -> webView.evaluateJavascript("window.onAuthResult && window.onAuthResult(" + ok + "," + safe + ")", null));
        }

        @JavascriptInterface
        public void logout() {
            licenseVerified = false;
            decryptedStudioBytes = null;
            stopNativeBuiltinMic();
            closeUsbHidDevice();
            getSharedPreferences(PREF_NAME, MODE_PRIVATE).edit().clear().apply();
            runOnUiThread(() -> webView.loadUrl("https://appassets.androidplatform.net/secure/gate.html"));
        }

        @JavascriptInterface
        public String connect() {
            if (!licenseVerified) return "Ứng dụng chưa kích hoạt bản quyền SoniMax!";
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
            if (!licenseVerified) return;
            if (usbConn == null || hex == null || hex.length() < 2) return;
            int n = hex.length() / 2;
            byte[] data = new byte[n];
            for (int i = 0; i < n; i++) data[i] = (byte) Integer.parseInt(hex.substring(i * 2, i * 2 + 2), 16);
            if (epOut != null) {
                usbConn.bulkTransfer(epOut, data, data.length, 250);
            } else if (usbIface != null) {
                usbConn.controlTransfer(0x21, 0x09, 0x0200, usbIface.getId(), data, data.length, 250);
            }
        }

        @JavascriptInterface
        public void disconnect() {
            closeUsbHidDevice();
        }

        @JavascriptInterface
        public String startBuiltinMic() {
            if (!licenseVerified) return "Ứng dụng chưa kích hoạt bản quyền SoniMax!";
            return startNativeBuiltinMic();
        }

        @JavascriptInterface
        public void stopBuiltinMic() {
            stopNativeBuiltinMic();
        }

        @JavascriptInterface
        public int getScreenWidthDp() {
            android.util.DisplayMetrics dm = getResources().getDisplayMetrics();
            return Math.round(dm.widthPixels / dm.density);
        }
    }
}
