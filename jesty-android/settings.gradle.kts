pluginManagement {
    repositories {
        google()
        // Google's Maven Central mirror avoids rate limits (HTTP 429) from
        // repo.maven.apache.org that intermittently broke CI builds; Gradle
        // falls through to mavenCentral() and the plugin portal for anything
        // the mirror does not carry.
        maven("https://maven-central.storage-download.googleapis.com/maven2/")
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        maven("https://maven-central.storage-download.googleapis.com/maven2/")
        mavenCentral()
    }
}

rootProject.name = "Jesty"
include(":app")
