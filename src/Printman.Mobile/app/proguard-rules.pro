# Keep org.json and ZXing model classes used with reflection-free JSON parsing.
-keep class org.json.** { *; }
-keep class com.google.zxing.** { *; }
-dontwarn org.slf4j.**
