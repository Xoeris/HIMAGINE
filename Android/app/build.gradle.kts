plugins {
    id("com.android.application")
}

android {
    namespace = "com.xoeris.himagine"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.xoeris.himagine"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"
        // Phones only: keeps the APK small enough to share.
        ndk { abiFilters += listOf("arm64-v8a") }
    }

    buildTypes {
        debug {
            // Debug builds get their own app ID, so they install next to the release app.
            applicationIdSuffix = ".debug"
        }
    }

    buildFeatures {
        viewBinding = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    implementation(project(":XIME.UI"))
    // Export, preview audio and voiceover (hand-written MediaCodec; mixes with HLIB.Audio).
    implementation(project(":XIME.Studio"))
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("androidx.constraintlayout:constraintlayout:2.2.0")
}
