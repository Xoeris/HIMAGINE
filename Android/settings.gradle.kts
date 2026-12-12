pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}
dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
    // XIME modules use the XIME version catalog; AGP is pinned to this app's version.
    versionCatalogs {
        create("libs") {
            from(files("../../../../libraries/open-source/XIME/Android/gradle/libs.versions.toml"))
            version("agp", "9.4.1")
        }
    }
}
rootProject.name = "HIMAGINE"
include(":app")

// XIME, shared across Xoeris apps (same layout as HIDE)
include(":XIME.UI")
project(":XIME.UI").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.UI")
include(":XIME.Studio")
project(":XIME.Studio").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Studio")
include(":XIME.Core")
project(":XIME.Core").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Core")
include(":XIME.Media")
project(":XIME.Media").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Media")
include(":XIME.Performance")
project(":XIME.Performance").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Performance")
include(":XIME.Animation")
project(":XIME.Animation").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Animation")
include(":XIME.Persistence")
project(":XIME.Persistence").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Persistence")
include(":XIME.Haptic")
project(":XIME.Haptic").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Haptic")
include(":XIME.Graphics")
project(":XIME.Graphics").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Graphics")
include(":XIME.Tools")
project(":XIME.Tools").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Tools")
include(":XIME.Imaging")
project(":XIME.Imaging").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Imaging")
include(":XIME.Terminal")
project(":XIME.Terminal").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Terminal")
include(":XIME.AI")
project(":XIME.AI").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.AI")
include(":XIME.Location")
project(":XIME.Location").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Location")
include(":XIME.Net")
project(":XIME.Net").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Net")
include(":XIME.Core.Native")
project(":XIME.Core.Native").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Core.Native")
include(":XIME.Graphics.Native")
project(":XIME.Graphics.Native").projectDir = file("../../../../libraries/open-source/XIME/Android/XIME.Graphics.Native")
