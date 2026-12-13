plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}
android {
    namespace = "com.zaxmill.fastdownloader"
    compileSdk = 35
    defaultConfig {
        applicationId = "com.zaxmill.fastdownloader"
        minSdk = 29
        targetSdk = 35
        versionCode = 4
        versionName = "0.2.0-alpha.3"
        ndk { abiFilters += listOf("arm64-v8a") }
    }
    flavorDimensions += "engine"
    productFlavors {
        create("lite") {
            dimension = "engine"
            manifestPlaceholders["appLabel"] = "FluxGet"
        }
        create("full") {
            dimension = "engine"
            manifestPlaceholders["appLabel"] = "FluxGet Full"
        }
    }
    buildTypes {
        release {
            // Optimized alpha only: production signing is not configured.
            signingConfig = signingConfigs.getByName("debug")
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    buildFeatures { compose = true }
    packaging { jniLibs.useLegacyPackaging = true }
    testOptions { unitTests.isReturnDefaultValues = true }
}
// Full's native-backed dependencies are not ready for R8 shrinking.
// Keep its tested debug packaging while Lite uses the optimized release variant.
androidComponents {
    beforeVariants(selector().withBuildType("release").withFlavor("engine" to "full")) {
        it.enable = false
    }
}
dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2025.04.01")
    implementation(composeBom)
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.ui:ui-tooling-preview")
    // Bundled yt-dlp/Python and FFmpeg; Android module distributed under GPL-3.0.
    add("fullImplementation", "io.github.junkfood02.youtubedl-android:library:0.18.1")
    add("fullImplementation", "io.github.junkfood02.youtubedl-android:ffmpeg:0.18.1")
    debugImplementation("androidx.compose.ui:ui-tooling")
    testImplementation("junit:junit:4.13.2")
}
