package com.anixias.celvi

import com.intellij.lang.Language
import com.intellij.openapi.fileTypes.LanguageFileType
import com.intellij.openapi.util.IconLoader
import javax.swing.Icon

object CelviLanguage : Language("Celvi")

object CelpLanguage : Language("CelviProject")

object CelviIcons {
	val FILE: Icon = IconLoader.getIcon("/icons/celvi.svg", CelviIcons::class.java)
	val PROJECT: Icon = IconLoader.getIcon("/icons/celviProject.svg", CelviIcons::class.java)
	val SOLUTION: Icon = IconLoader.getIcon("/icons/celviSolution.svg", CelviIcons::class.java)
}

object CelviFileType : LanguageFileType(CelviLanguage) {
	override fun getName() = "Celvi"
	override fun getDescription() = "Celvi source"
	override fun getDefaultExtension() = "ce"
	override fun getIcon() = CelviIcons.FILE
}

object CelpFileType : LanguageFileType(CelpLanguage) {
	override fun getName() = "Celvi Project"
	override fun getDescription() = "Celvi project"
	override fun getDefaultExtension() = "celp"
	override fun getIcon() = CelviIcons.PROJECT
}

object CelsFileType : LanguageFileType(CelpLanguage, true) {
	override fun getName() = "Celvi Solution"
	override fun getDescription() = "Celvi solution"
	override fun getDefaultExtension() = "cels"
	override fun getIcon() = CelviIcons.SOLUTION
}
