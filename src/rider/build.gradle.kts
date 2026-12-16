plugins {
	id("org.jetbrains.kotlin.jvm") version "2.4.21"
	id("org.jetbrains.intellij.platform") version "2.19.0"
}

group = "org.celvi-lang"
version = rootDir.resolve("version.txt").readText().trim() +
	if (providers.gradleProperty("celviRelease").isPresent) "" else "+dev"

val riderPath = providers.gradleProperty("riderPath")

val riderVersion = providers.gradleProperty("riderVersion").orElse("2026.1.5")

kotlin {
	jvmToolchain(21)
}

repositories {
	mavenCentral()
	intellijPlatform {
		defaultRepositories()
	}
}

dependencies {
	intellijPlatform {
		if (riderPath.isPresent)
			local(riderPath)
		else
			rider(riderVersion) { useInstaller = false }
		
		bundledModule("intellij.spellchecker")
		bundledPlugin("com.intellij.cidr.debugger")
	}
	
	testImplementation(kotlin("test-junit5"))
	testRuntimeOnly("org.junit.platform:junit-platform-launcher:1.12.2")
	testRuntimeOnly("junit:junit:4.13.2")
}

intellijPlatform {
	pluginConfiguration {
		ideaVersion {
			sinceBuild = "261"
			untilBuild = provider { null }
		}
	}
	
	buildSearchableOptions = false
	instrumentCode = false
}

tasks.processResources {
	from(rootDir.resolve("../../LICENSE")) {
		into("META-INF")
	}
}

tasks.test {
	useJUnitPlatform()
	systemProperty("celvi.cases", rootDir.resolve("../csharp/Celvi.Tests/Cases").absolutePath)
	systemProperty("celvi.tokens", rootDir.resolve("../csharp/Celvi.Core/Text/TokenType.cs").absolutePath)
}
