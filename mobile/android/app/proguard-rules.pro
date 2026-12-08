# Keep the bundled native-backed media APIs and their reflective model classes.
# Lite does not contain these packages, so these rules add no code to Lite.
-keep class com.yausername.** { *; }
-keep class com.fasterxml.jackson.** { *; }
-keep class org.apache.commons.** { *; }
-keepclasseswithmembernames,includedescriptorclasses class * {
    native <methods>;
}
-keepattributes Signature,*Annotation*,InnerClasses,EnclosingMethod
