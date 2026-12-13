package com.anixias.celvi.projects

import com.anixias.celvi.CelviIcons
import com.anixias.celvi.run.CelviProjects
import com.intellij.ide.SelectInContext
import com.intellij.ide.projectView.ProjectView
import com.intellij.ide.util.treeView.AbstractTreeNode
import com.intellij.openapi.project.Project
import com.intellij.openapi.project.guessProjectDir
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.util.ui.tree.TreeUtil
import com.jetbrains.rider.projectView.views.SolutionViewNode
import com.jetbrains.rider.projectView.views.SolutionViewPaneBase
import com.jetbrains.rider.projectView.views.SolutionViewRootNodeBase
import com.jetbrains.rider.projectView.views.getChildrenForSolutionView
import com.jetbrains.rider.projectView.views.impl.SolutionViewSelectInTargetBase
import com.jetbrains.rider.projectView.views.solutionExplorer.SolutionExplorerViewSettings
import com.jetbrains.rider.workspaceModel.WorkspaceUserModelUpdater
import java.nio.file.Files
import java.nio.file.Path
import javax.swing.JComponent

object CelviExplorerSettings : SolutionExplorerViewSettings {
	override fun isShowAllFiles(project: Project) = false
	override fun isShowProjectImports() = false
	override fun isFoldersAlwaysOnTop() = true
	override fun isDiagnosticMode() = false
}

class CelviExplorer(project: Project) : SolutionViewPaneBase(project, CelviExplorerRootNode(project)) {
	companion object {
		const val ID = "CelviExplorer"
		private const val Title = "Celvi"
		private const val Weight = 1

		fun tryGetInstance(project: Project): CelviExplorer? =
			ProjectView.getInstance(project).getProjectViewPaneById(ID) as? CelviExplorer

		fun hasProjects(project: Project): Boolean = project.basePath?.let { hasProjects(Path.of(it), 3) } == true

		private fun hasProjects(folder: Path, depth: Int): Boolean {
			val entries = runCatching { Files.list(folder).use { it.toList() } }.getOrNull() ?: return false
			if (entries.any { Files.isRegularFile(it) && CelviProjects.isProjectOrSolution(it.fileName.toString()) })
				return true

			return depth > 0 && entries.any {
				Files.isDirectory(it) && !it.fileName.toString().startsWith(".") && hasProjects(it, depth - 1)
			}
		}
	}

	override fun isInitiallyVisible() = hasProjects(project)

	override fun getTitle() = Title

	override fun getIcon() = CelviIcons.FILE

	override fun getId() = ID

	override fun getWeight() = Weight

	override fun createComponent(): JComponent = super.createComponent().also { expandSolution() }

	fun expandSolution() {
		if (CelviProjects.solutionOf(project) != null)
			TreeUtil.promiseExpand(tree ?: return, 2)
	}

	override fun createSelectInTarget() = object : SolutionViewSelectInTargetBase(project) {
		override fun canSelect(context: SelectInContext) = true

		override fun selectIn(context: SelectInContext?, requestFocus: Boolean) {
			context?.let { select(it, null, requestFocus) }
		}

		override fun toString() = Title

		override fun getMinorViewId() = ID

		override fun getWeight() = Weight.toFloat()
	}
}

class CelviExplorerRootNode(project: Project) : SolutionViewRootNodeBase(project) {
	override fun createComparator(): Comparator<AbstractTreeNode<*>> {
		val nodes = super.createComparator()
		return compareBy<AbstractTreeNode<*>> { rankOf(it) }.then(nodes)
	}

	private fun rankOf(node: AbstractTreeNode<*>) = when {
		node is CelviReferencesNode -> 0
		node is CelviProjectNode || node is SolutionViewNode<*> && node.virtualFile?.isDirectory == true -> 1
		else -> 2
	}

	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> {
		CelviProjects.solutionOf(myProject)?.let { return mutableListOf(CelviSolutionNode(myProject, it)) }
		val nodes = mutableListOf<AbstractTreeNode<*>>()
		val roots = listOfNotNull(myProject.guessProjectDir()) + WorkspaceUserModelUpdater.getInstance(myProject)
			.getAttachedFolders()
			.mapNotNull { LocalFileSystem.getInstance().findFileByIoFile(it) }

		for (root in roots.distinct()) {
			val projects = CelviProjects.projectFilesIn(root)
			if (projects.isNotEmpty()) {
				projects.mapTo(nodes) { CelviProjectNode(myProject, it, CelviExplorerSettings) }
				continue
			}

			val (folders, files) = root.getChildrenForSolutionView().partition { it.isDirectory }
			for (folder in folders.filter { !it.name.startsWith(".") }.sortedBy { it.name.lowercase() }) {
				val inner = CelviProjects.projectFilesIn(folder)
				if (inner.isEmpty())
					nodes += CelviFileNode(myProject, folder, CelviExplorerSettings)
				else
					inner.mapTo(nodes) { CelviProjectNode(myProject, it, CelviExplorerSettings) }
			}

			for (file in files.sortedBy { it.name.lowercase() })
				nodes += CelviFileNode(myProject, file, CelviExplorerSettings)
		}

		return nodes
	}
}
