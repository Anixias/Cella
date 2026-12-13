package com.anixias.celvi.projects

import com.anixias.celvi.CelviIcons
import com.anixias.celvi.run.CelviProjects
import com.anixias.celvi.server.CelviServer
import com.google.gson.JsonArray
import com.intellij.ide.util.treeView.AbstractTreeNode
import com.intellij.openapi.actionSystem.ActionPlaces
import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.CommonDataKeys
import com.intellij.openapi.actionSystem.PlatformCoreDataKeys
import com.intellij.openapi.actionSystem.remoting.ActionRemoteBehaviorSpecification
import com.intellij.openapi.command.WriteCommandAction
import com.intellij.openapi.fileChooser.FileChooser
import com.intellij.openapi.fileChooser.FileChooserDescriptor
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.ComboBox
import com.intellij.openapi.ui.DialogWrapper
import com.intellij.openapi.ui.InputValidator
import com.intellij.openapi.ui.Messages
import com.intellij.openapi.ui.ValidationInfo
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VfsUtil
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.ui.components.JBTextField
import com.intellij.ui.components.dialog
import com.intellij.ui.dsl.builder.AlignX
import com.intellij.ui.dsl.builder.panel
import com.intellij.util.ui.JBUI
import com.jetbrains.rider.projectView.views.SolutionViewNode
import com.jetbrains.rider.projectView.views.solutionExplorer.SolutionExplorerViewPane
import javax.swing.JComponent
import javax.swing.SwingUtilities

object CelviSelection {
	fun nodes(event: AnActionEvent): List<AbstractTreeNode<*>> {
		val project = event.project ?: return emptyList()
		val component = event.getData(PlatformCoreDataKeys.CONTEXT_COMPONENT) ?: return emptyList()
		val pane = listOfNotNull(CelviExplorer.tryGetInstance(project), SolutionExplorerViewPane.tryGetInstance(project))
			.firstOrNull { pane -> pane.tree?.let { component === it || SwingUtilities.isDescendingFrom(component, it) } == true }
			?: return emptyList()

		val selected = event.getData(PlatformCoreDataKeys.SELECTED_ITEMS).orEmpty().filterIsInstance<AbstractTreeNode<*>>()
		return selected.ifEmpty { pane.getSelectedNodes() }
	}

	fun project(event: AnActionEvent): VirtualFile? {
		when (val node = nodes(event).singleOrNull()) {
			is CelviProjectNode -> return node.celp
			is CelviReferencesNode -> return CelviProjectModel.get(node.project ?: return null).virtualFile(node.info.path)
		}

		if (!ActionPlaces.isPopupPlace(event.place))
			return null

		return event.getData(CommonDataKeys.VIRTUAL_FILE)?.takeIf { it.extension == "celp" }
	}
}

abstract class CelviProjectAction : AnAction(), ActionRemoteBehaviorSpecification.Frontend {
	override fun getActionUpdateThread() = ActionUpdateThread.BGT
}

class CelviPropertiesAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		event.presentation.isEnabledAndVisible = event.project != null && CelviSelection.project(event) != null
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		val celp = CelviSelection.project(event) ?: return
		val loaded = CelviProjectEdits.load(project, celp, true) ?: return
		CelviPropertiesDialog(project, loaded).show()
	}
}

class CelviAddReferenceAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		event.presentation.isEnabledAndVisible = event.project != null && CelviSelection.project(event) != null
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		val celp = CelviSelection.project(event) ?: return
		val loaded = CelviProjectEdits.load(project, celp, false) ?: return
		CelviAddReferenceDialog(project, loaded).show()
	}
}

class CelviRemoveReferenceAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		val nodes = CelviSelection.nodes(event)
		event.presentation.isEnabledAndVisible = nodes.isNotEmpty() && nodes.all { it is CelviReferenceNode }
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		val model = CelviProjectModel.get(project)
		val references = CelviSelection.nodes(event).filterIsInstance<CelviReferenceNode>().map { it.reference }
		for ((owner, owned) in references.groupBy { it.owner }) {
			val celp = model.virtualFile(owner) ?: continue
			val edits = JsonArray()
			for (reference in owned.sortedByDescending { it.index })
				edits.add(CelviProjectEdits.edit(reference.condition) { addProperty("removeReference", reference.index) })

			if (!CelviProjectEdits.apply(project, celp, edits))
				return
		}
	}
}

abstract class CelviSolutionAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		event.presentation.isEnabledAndVisible = CelviSelection.nodes(event).singleOrNull() is CelviSolutionNode
		event.presentation.icon = CelviIcons.PROJECT
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		change(project, CelviProjects.solutionOf(project) ?: return)
	}

	protected abstract fun change(project: Project, solution: VirtualFile)
}

class CelviNewProjectAction : CelviSolutionAction() {
	override fun change(project: Project, solution: VirtualFile) {
		val name = JBTextField(30)
		val kind = ComboBox(CelviTemplates.kinds)
		val content = panel {
			row("Name:") { cell(name).align(AlignX.FILL) }
			row("Type:") { cell(kind) }
		}

		dialog("New Celvi Project", content, focusedComponent = name, project = project) {
			FileDocumentManager.getInstance().saveAllDocuments()
			val error = if (name.text.isBlank()) "Enter a name" else CelviProjectEdits.runWithProgress(project, "Creating project") {
				CelviTemplates.create(solution.parent.toNioPath(), kind.selectedItem, name.text.trim())
			}

			error?.let { listOf(ValidationInfo(it, name)) }
		}.show()
	}
}

class CelviAddProjectAction : CelviSolutionAction() {
	override fun change(project: Project, solution: VirtualFile) {
		val model = CelviProjectModel.get(project)
		val descriptor = FileChooserDescriptor(true, false, false, false, false, true).withFileFilter { it.extension == "celp" }
		val edits = JsonArray()
		for (celp in FileChooser.chooseFiles(descriptor, project, solution.parent)) {
			if (model.find(celp.toNioPath())?.isListed != true)
				edits.add(CelviProjectEdits.edit(null) { addProperty("addProject", CelviServer.uriOf(celp)) })
		}

		CelviProjectEdits.apply(project, solution, edits, "Add Project")
	}
}

class CelviRemoveProjectAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		val nodes = CelviSelection.nodes(event)
		event.presentation.isEnabledAndVisible = nodes.isNotEmpty() &&
			nodes.all { it is CelviProjectNode && CelviProjectModel.get(it.project!!).find(it.path)?.isListed == true }
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		val edits = JsonArray()
		for (node in CelviSelection.nodes(event).filterIsInstance<CelviProjectNode>())
			edits.add(CelviProjectEdits.edit(null) { addProperty("removeProject", CelviServer.uriOf(node.celp)) })

		CelviProjectEdits.apply(project, CelviProjects.solutionOf(project) ?: return, edits, "Remove Project")
	}
}

class CelviNewFileAction : CelviProjectAction() {
	override fun update(event: AnActionEvent) {
		event.presentation.isEnabledAndVisible = event.project != null && folderOf(event) != null
		event.presentation.icon = CelviIcons.FILE
	}

	override fun actionPerformed(event: AnActionEvent) {
		val project = event.project ?: return
		val folder = folderOf(event) ?: return
		val name = Messages.showInputDialog(project, "Name:", "New Celvi File", null, "", object : InputValidator {
			override fun checkInput(inputString: String) = inputString.isNotBlank() &&
				folder.findChild("${inputString.trim().removeSuffix(".ce")}.ce") == null

			override fun canClose(inputString: String) = checkInput(inputString)
		})?.trim()?.removeSuffix(".ce") ?: return

		val text = moduleOf(folder)?.let { "mod $it\n\n" } ?: ""
		val file = WriteCommandAction.writeCommandAction(project).withName("New Celvi File").compute<VirtualFile, Exception> {
			folder.createChildData(this, "$name.ce").also { VfsUtil.saveText(it, text) }
		}

		FileEditorManager.getInstance(project).openFile(file, true)
	}

	private fun folderOf(event: AnActionEvent): VirtualFile? {
		val selected = CelviSelection.nodes(event).singleOrNull()
		val file = when (selected) {
			is CelviProjectNode -> selected.celp.parent
			null -> event.getData(CommonDataKeys.VIRTUAL_FILE)
			else -> (selected as? SolutionViewNode<*>)?.virtualFile
		} ?: return null

		val folder = if (file.isDirectory) file else file.parent ?: return null
		return folder.takeIf { CelviProjects.find(it) != null }
	}

	private fun moduleOf(folder: VirtualFile): String? {
		val project = CelviProjects.find(folder) ?: return null
		val projectFolder = project.parent?.let { LocalFileSystem.getInstance().findFileByNioFile(it) }
		for (candidate in listOfNotNull(folder, projectFolder)) {
			val module = candidate.children.filter { it.extension == "ce" }.sortedBy { it.name }
				.firstNotNullOfOrNull { file -> VfsUtil.loadText(file).lineSequence()
					.map { it.trim() }
					.firstOrNull { it.startsWith("mod ") }
					?.removePrefix("mod ")
					?.trim() }

			if (module != null)
				return module
		}

		return CelviProjects.name(project)
	}
}

class CelviAddReferenceDialog(private val project: Project, private val loaded: LoadedProject) : DialogWrapper(project) {
	private val editor = CelviReferencesEditor(project, loaded.celp.toNioPath().normalize(), loaded.projects)

	init {
		title = "Add Reference"
		editor.show(loaded.settings.references.filter { it.condition == null }.map { ReferenceChoice(it.target, it.alias) },
			true)

		init()
	}

	override fun createCenterPanel(): JComponent = editor.component.apply {
		preferredSize = JBUI.size(560, 320)
	}

	override fun doOKAction() {
		val edits = JsonArray()
		CelviProjectEdits.referenceEdits(loaded.settings.references, editor.read(), null).forEach(edits::add)
		if (CelviProjectEdits.apply(project, loaded.celp, edits))
			super.doOKAction()
	}
}
