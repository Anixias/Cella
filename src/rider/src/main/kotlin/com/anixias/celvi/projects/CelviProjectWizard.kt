package com.anixias.celvi.projects

import com.anixias.celvi.CelviIcons
import com.anixias.celvi.run.CelviBuild
import com.intellij.execution.configurations.GeneralCommandLine
import com.intellij.execution.util.ExecUtil
import com.intellij.ide.util.projectWizard.WizardContext
import com.intellij.ide.wizard.AbstractNewProjectWizardStep
import com.intellij.ide.wizard.GeneratorNewProjectWizard
import com.intellij.ide.wizard.NewProjectWizardBaseData.Companion.baseData
import com.intellij.ide.wizard.NewProjectWizardChainStep.Companion.nextStep
import com.intellij.ide.wizard.NewProjectWizardStep
import com.intellij.ide.wizard.RootNewProjectWizardStep
import com.intellij.notification.NotificationGroupManager
import com.intellij.notification.NotificationType
import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.ComboBox
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.ui.components.JBCheckBox
import com.intellij.ui.dsl.builder.Panel
import com.jetbrains.rider.projectView.projectTemplates.wizardTemplates.adapter.RiderProjectWizardMode
import com.jetbrains.rider.projectView.projectTemplates.wizardTemplates.adapter.WizardMode
import com.jetbrains.rider.projectView.projectTemplates.wizardTemplates.common.riderNewProjectWizardBaseStep
import java.nio.file.Files
import java.nio.file.Path
import java.nio.charset.StandardCharsets

class CelviProjectWizard : GeneratorNewProjectWizard, RiderProjectWizardMode {
	override val id = "Celvi"
	override val name = "Celvi"
	override val icon = CelviIcons.FILE
	override val wizardMode = WizardMode.NEW_SOLUTION_ONLY

	override fun createStep(context: WizardContext): NewProjectWizardStep = RootNewProjectWizardStep(context)
		.nextStep(::riderNewProjectWizardBaseStep)
		.nextStep(::CelviTemplateStep)
}

object CelviTemplates {
	val kinds = arrayOf("Executable", "Library")

	fun create(folder: Path, kind: Any?, vararg arguments: String): String? {
		val celvi = CelviBuild.findCelvi() ?: return "Install Celvi, or set it in Settings | Languages & Frameworks | Celvi."
		val command = listOfNotNull(celvi, "new", "--lib".takeIf { kind == kinds[1] }) + arguments
		val output = runCatching {
			Files.createDirectories(folder)
			ExecUtil.execAndGetOutput(GeneralCommandLine(command)
				.withWorkDirectory(folder.toFile())
				.withCharset(StandardCharsets.UTF_8), 30000)
		}.getOrElse { return it.message ?: "Couldn't run '$celvi'." }

		LocalFileSystem.getInstance().refreshIoFiles(listOf(folder.toFile()), true, true, null)
		return if (output.exitCode == 0) null else output.stdout.ifBlank { output.stderr }.trim()
	}
}

class CelviTemplateStep(parent: NewProjectWizardStep) : AbstractNewProjectWizardStep(parent) {
	private val kind = ComboBox(CelviTemplates.kinds)
	private val gitignore = JBCheckBox("Add .gitignore")

	override fun setupUI(builder: Panel) {
		builder.row("Type:") { cell(kind) }
		builder.row { cell(gitignore) }
	}

	override fun setupProject(project: Project) {
		val data = baseData ?: return
		val options = if (gitignore.isSelected) arrayOf("--gitignore") else emptyArray()
		CelviTemplates.create(Path.of(data.contentEntryPath), kind.selectedItem, *options)?.let { report(project, it) }
	}

	private fun report(project: Project, message: String) {
		NotificationGroupManager.getInstance().getNotificationGroup("Celvi")
			.createNotification("Couldn't create the project", message, NotificationType.ERROR)
			.notify(project)
	}
}
