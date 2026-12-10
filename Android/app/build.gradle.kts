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
        externalNativeBuild {
            cmake {
                arguments += listOf(
                    "-DHLIB_BUILD_TESTS=OFF",
                    "-DHLIB_BUILD_ENGINE=OFF",
                    "-DHLIB_BUILD_CODEEDITOR=OFF",
                    "-DHLIB_BUILD_IMAGING=ON"
                )
            }
        }
    }

    buildFeatures {
        viewBinding = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    externalNativeBuild {
        cmake {
            path = file("../../../../../libraries/open-source/HLIB/CMakeLists.txt")
        }
    }

    sourceSets {
        getByName("main") {
            java.srcDirs("../../../../../libraries/open-source/HLIB/bindings/jni/java")
        }
    }
}

dependencies {
    implementation(project(":XIME.UI"))
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("androidx.constraintlayout:constraintlayout:2.2.0")
}
