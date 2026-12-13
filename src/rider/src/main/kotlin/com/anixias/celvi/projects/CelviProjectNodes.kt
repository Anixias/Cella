package com.anixias.celvi.projects

import com.anixias.celvi.CelviIcons
import com.anixias.celvi.run.CelviProjects
import com.intellij.icons.AllIcons
import com.intellij.ide.projectView.PresentationData
import com.intellij.ide.projectView.ProjectView
import com.intellij.ide.util.treeView.AbstractTreeNode
import com.intellij.openapi.fileEditor.OpenFileDescriptor
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VfsUtil
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.problems.WolfTheProblemSolver
import com.intellij.ui.SimpleTextAttributes
import com.jetbrains.rider.projectView.nodes.getScopeColor
import com.jetbrains.rider.projectView.views.SolutionViewNode
import com.jetbrains.rider.projectView.views.getChildrenForSolutionView
import com.jetbrains.rider.projectView.views.navigateToSolutionView
import com.jetbrains.rider.projectView.views.solutionExplorer.SolutionExplorerCustomization
import com.jetbrains.rider.projectView.views.solutionExplorer.SolutionExplorerViewSettings
import com.jetbrains.rider.projectView.views.solutionExplorer.nodes.SolutionExplorerFileNode
import com.jetbrains.rider.projectView.workspace.ProjectModelEntity
import java.nio.file.Path

class CelviSolutionExplorerCustomization(project: Project) : SolutionExplorerCustomization(project) {
	override fun modifyChildren(
		entity: ProjectModelEntity,
		settings: SolutionExplorerViewSettings,
		children: MutableList<AbstractTreeNode<*>>) =
		wrapProjects(children.mapNotNull { fileOf(it)?.parent }.distinct().singleOrNull(), settings, children)

	override fun modifyChildren(
		file: VirtualFile,
		settings: SolutionExplorerViewSettings,
		children: MutableList<AbstractTreeNode<*>>) = wrapProjects(file.takeIf { it.isDirectory }, settings, children)

	private fun wrapProjects(
		folder: VirtualFile?,
		settings: SolutionExplorerViewSettings,
		children: MutableList<AbstractTreeNode<*>>) {
		val projects = folder?.let(CelviProjects::projectFilesIn).orEmpty()
		if (projects.isEmpty()) {
			replaceProjectFolders(settings, children)
			return
		}

		val files = children.filter { fileOf(it)?.parent == folder }
		val index = files.firstOrNull()?.let(children::indexOf) ?: children.size
		children.removeAll(files.toSet())
		children.addAll(index.coerceAtMost(children.size), projects.map { CelviProjectNode(project, it, settings) })
	}

	private fun replaceProjectFolders(settings: SolutionExplorerViewSettings, children: MutableList<AbstractTreeNode<*>>) {
		val iterator = children.listIterator()
		while (iterator.hasNext()) {
			val folder = fileOf(iterator.next())?.takeIf { it.isDirectory } ?: continue
			val projects = CelviProjects.projectFilesIn(folder)
			if (projects.isEmpty())
				continue

			iterator.remove()
			for (celp in projects)
				iterator.add(CelviProjectNode(project, celp, settings))
		}
	}

	private fun fileOf(node: AbstractTreeNode<*>): VirtualFile? = when (node) {
		is CelviProjectNode, is CelviReferencesNode, is CelviReferenceNode -> null
		is SolutionViewNode<*> -> node.virtualFile?.takeIf { it.isValid }
		else -> null
	}
}

class CelviSolutionNode(project: Project, cels: VirtualFile) : CelviFileNode(project, cels, CelviExplorerSettings) {
	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> {
		val model = CelviProjectModel.get(myProject)
		val paths = model.solutionProjects.map { it.path }
		return paths.filter { path -> paths.none { it.parent != path.parent && path.startsWith(it.parent) } }
			.mapNotNull(model::virtualFile)
			.sortedBy { it.name.lowercase() }
			.mapTo(mutableListOf()) { CelviProjectNode(myProject, it, CelviExplorerSettings) }
	}

	override fun update(presentation: PresentationData) {
		presentation.setIcon(CelviIcons.SOLUTION)
		presentation.addText(value.nameWithoutExtension, SimpleTextAttributes.REGULAR_ATTRIBUTES)
	}

	override fun hasProblemFileBeneath() =
		WolfTheProblemSolver.getInstance(myProject).hasProblemFilesBeneath { contains(it) }

	override fun contains(file: VirtualFile) = file == value || children.any { (it as CelviProjectNode).contains(file) }
}

class CelviProjectNode(project: Project, celp: VirtualFile, private val settings: SolutionExplorerViewSettings) :
	SolutionViewNode<VirtualFile>(project, celp) {
	companion object {
		private val hiddenFolders = setOf("bin", "obj", ".idea")
	}

	val celp: VirtualFile get() = value

	val path: Path get() = celp.toNioPath()

	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> {
		val folder = celp.parent ?: return mutableListOf()
		val nodes = mutableListOf<AbstractTreeNode<*>>()
		val info = CelviProjectModel.get(myProject).find(path)
		if (info != null && info.references.isNotEmpty())
			nodes += CelviReferencesNode(myProject, info)

		val showAll = settings.isShowAllFiles(myProject)
		val (folders, files) = folder.getChildrenForSolutionView().partition { it.isDirectory }
		for (child in folders.sortedBy { it.name.lowercase() }) {
			if (!showAll && child.name in hiddenFolders)
				continue

			val projects = CelviProjects.projectFilesIn(child)
			if (projects.isEmpty())
				nodes += CelviFileNode(myProject, child, settings)
			else
				projects.mapTo(nodes) { CelviProjectNode(myProject, it, settings) }
		}
		
		for (child in files.sortedBy { it.name.lowercase() }) {
			if (child.extension != "celp")
				nodes += CelviFileNode(myProject, child, settings)
		}

		return nodes
	}

	override fun update(presentation: PresentationData) {
		presentation.setIcon(CelviIcons.PROJECT)
		presentation.addText(celp.nameWithoutExtension, SimpleTextAttributes.REGULAR_ATTRIBUTES)
	}

	override fun getVirtualFile(): VirtualFile? = celp.parent
	
	override fun hasProblemFileBeneath() =
		WolfTheProblemSolver.getInstance(myProject).hasProblemFilesBeneath { contains(it) }
	
	override fun contains(file: VirtualFile): Boolean = celp.parent?.let { VfsUtil.isAncestor(it, file, false) } == true

	override fun canNavigate() = true

	override fun canNavigateToSource() = true

	override fun navigate(requestFocus: Boolean) = OpenFileDescriptor(myProject, celp).navigate(requestFocus)
}

open class CelviFileNode(project: Project, file: VirtualFile, private val settings: SolutionExplorerViewSettings) :
	SolutionViewNode<VirtualFile>(project, file) {
	private val inner = SolutionExplorerFileNode(project, file, emptyList(), settings, false, false)
	
	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> = inner.children.mapTo(mutableListOf()) { child ->
		if (child is SolutionExplorerFileNode) CelviFileNode(myProject, child.virtualFile, settings) else child
	}
	
	override fun update(presentation: PresentationData) {
		inner.update()
		presentation.copyFrom(inner.presentation)
	}
	
	override fun hasProblemFileBeneath(): Boolean {
		val solver = WolfTheProblemSolver.getInstance(myProject)
		return if (value.isDirectory) solver.hasProblemFilesBeneath { contains(it) } else solver.isProblemFile(value)
	}
	
	override fun getVirtualFile(): VirtualFile = value
	
	override fun contains(file: VirtualFile) = inner.contains(file)
	
	override fun getBackgroundColor() = value.getScopeColor(myProject, false, true)
	
	override fun getName() = inner.name
	
	override fun canNavigate() = inner.canNavigate()
	
	override fun canNavigateToSource() = inner.canNavigateToSource()
	
	override fun navigate(requestFocus: Boolean) = inner.navigate(requestFocus)
}

data class CelviReferencesKey(val owner: Path)

class CelviReferencesNode(project: Project, val info: CelviProjectInfo) :
	SolutionViewNode<CelviReferencesKey>(project, CelviReferencesKey(info.path)) {
	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> =
		info.references.mapTo(mutableListOf()) { CelviReferenceNode(myProject, it) }

	override fun update(presentation: PresentationData) {
		presentation.setIcon(AllIcons.Nodes.PpLibFolder)
		presentation.addText("References", SimpleTextAttributes.REGULAR_ATTRIBUTES)
	}

	override fun contains(file: VirtualFile) = false
}

class CelviReferenceNode(project: Project, val reference: CelviReference) :
	SolutionViewNode<CelviReference>(project, reference) {
	override fun calculateChildren(): MutableList<AbstractTreeNode<*>> = mutableListOf()

	override fun isAlwaysLeaf() = true

	override fun update(presentation: PresentationData) {
		presentation.setIcon(CelviIcons.PROJECT)
		presentation.addText(reference.name,
			if (reference.exists) SimpleTextAttributes.REGULAR_ATTRIBUTES else SimpleTextAttributes.ERROR_ATTRIBUTES)

		reference.condition?.let { presentation.addText("  $it", SimpleTextAttributes.GRAYED_ATTRIBUTES) }
	}

	override fun contains(file: VirtualFile) = false

	override fun canNavigate() = reference.exists

	override fun canNavigateToSource() = false

	override fun navigate(requestFocus: Boolean) {
		val model = CelviProjectModel.get(myProject)
		val explorer = CelviExplorer.tryGetInstance(myProject)
		if (explorer != null && ProjectView.getInstance(myProject).currentViewId == CelviExplorer.ID) {
			explorer.select(null, model.virtualFile(reference.target) ?: return, requestFocus)
			return
		}

		myProject.navigateToSolutionView(model.virtualFile(reference.target.parent) ?: return, requestFocus)
	}
}
