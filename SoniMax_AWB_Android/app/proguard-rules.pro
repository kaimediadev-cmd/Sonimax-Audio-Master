# SoniMax Shield R8/ProGuard Rules
-optimizationpasses 5
-allowaccessmodification
-repackageclasses 's'
-overloadaggressively

# Keep WebView JavascriptInterface methods so WebView JS bridge works
-keepclassmembers class * {
    @android.webkit.JavascriptInterface <methods>;
}
-keepattributes JavascriptInterface, *Annotation*

# Strip all debug logs
-assumenosideeffects class android.util.Log {
    public static boolean isLoggable(java.lang.String, int);
    public static int v(...);
    public static int d(...);
    public static int i(...);
    public static int w(...);
    public static int e(...);
}
