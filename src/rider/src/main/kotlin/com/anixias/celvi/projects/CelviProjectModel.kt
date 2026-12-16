package com.anixias.celvi.projects

import com.anixias.celvi.run.CelviProjects
import com.anixias.celvi.server.CelviServer
import com.google.gson.JsonArray
import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.service
import com.intellij.openapi.project.Project
import com.intellij.openapi.vcs.FileStatusListener
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.vfs.VirtualFileManager
import com.intellij.openapi.vfs.newvfs.BulkFileListener
import com.intellij.openapi.vfs.newvfs.events.VFileContentChangeEvent
import com.intellij.openapi.vfs.newvfs.events.VFileEvent
import com.intellij.problems.ProblemListener
import com.intellij.util.Alarm
import com.jetbrains.rider.projectView.isDirectorySolution
import com.jetbrains.rider.projectView.views.solutionExplorer.SolutionExplorerViewPane
import com.jetbrains.rider.workspaceModel.WorkspaceUserModelUpdater
import java.net.URI
import java.nio.file.Path

data class CelviReference(
	val owner: Path,
	val target: Path,
	val path: String,
	val alias: String?,
	val condition: String?,
	val index: Int,
	val exists: Boolean) {
	val name: String get() = target.fileName.toString().removeSuffix(".celp")
}

data class CelviProjectInfo(
	val path: Path,
	val name: String,
	val outputType: String?,
	val referenceable: Boolean,
	val isInSolution: Boolean,
	val isListed: Boolean,
	val references: List<CelviReference>) {
	val isExecutable: Boolean get() = outputType == "Executable" || outputType == "WindowedExecutable"
}

@Service(Service.Level.PROJECT)
class CelviProjectModel(private val project: Project) : Disposable {
	companion object {
		fun get(project: Project): CelviProjectModel = project.service()

		fun pathOf(uri: String): Path = Path.of(URI(uri)).normalize()

		fun parse(projects: JsonArray): List<CelviProjectInfo> = projects.mapNotNull { element ->
			val entry = element as? JsonObject ?: return@mapNotNull null
			val path = pathOf(entry.text("uri") ?: return@mapNotNull null)
			CelviProjectInfo(path, entry.text("name") ?: path.fileName.toString().removeSuffix(".celp"),
				entry.text("outputType"), entry.get("referenceable")?.asBoolean == true,
				entry.text("solution") != null, entry.get("listed")?.asBoolean == true,
				entry.getAsJsonArray("references")?.mapNotNull { parseReference(path, it) }.orEmpty())
		}

		private fun parseReference(owner: Path, element: JsonElement): CelviReference? {
			val entry = element as? JsonObject ?: return null
			return CelviReference(owner, pathOf(entry.text("uri") ?: return null), entry.text("path") ?: return null,
				entry.text("alias"), entry.text("condition"), entry.get("index")?.asInt ?: return null,
				entry.get("exists")?.asBoolean == true)
		}

		fun JsonObject.text(name: String): String? = get(name)?.takeIf { it.isJsonPrimitive }?.asString
	}

	private val alarm = Alarm(Alarm.ThreadToUse.POOLED_THREAD, this)
	private val explorerAlarm = Alarm(Alarm.ThreadToUse.SWING_THREAD, this)

	@Volatile
	var projects: List<CelviProjectInfo> = emptyList()
		private set

	val solutionProjects get() = projects.filter { it.isInSolution }

	init {
		refresh()
		val connection = project.messageBus.connect(this)
		connection.subscribe(VirtualFileManager.VFS_CHANGES, object : BulkFileListener {
			override fun after(events: List<VFileEvent>) {
				if (events.any { CelviProjects.isProjectOrSolution(it.path) })
					refresh()
				
				if (events.any { it !is VFileContentChangeEvent })
					updateExplorer()
			}
		})
		
		connection.subscribe(ProblemListener.TOPIC, object : ProblemListener {
			override fun problemsAppeared(file: VirtualFile) = updateStatuses()
			
			override fun problemsDisappeared(file: VirtualFile) = updateStatuses()
		})
		
		connection.subscribe(FileStatusListener.TOPIC, object : FileStatusListener {
			override fun fileStatusesChanged() = updateStatuses()
			
			override fun fileStatusChanged(virtualFile: VirtualFile) = updateStatuses()
		})
	}
	
	private fun updateExplorer() {
		explorerAlarm.cancelAllRequests()
		explorerAlarm.addRequest({ CelviExplorer.tryGetInstance(project)?.updateFromRoot(true) }, 300)
	}
	
	private fun updateStatuses() {
		explorerAlarm.cancelAllRequests()
		explorerAlarm.addRequest({
			CelviExplorer.tryGetInstance(project)?.updateFromRoot(true)
			if (projects.isNotEmpty())
				SolutionExplorerViewPane.tryGetInstance(project)?.updateFromRoot(true)
		}, 300)
	}

	fun find(celp: Path): CelviProjectInfo? {
		val normalized = celp.normalize()
		return projects.firstOrNull { it.path == normalized }
	}

	fun refresh() {
		alarm.cancelAllRequests()
		alarm.addRequest({
			val server = CelviServer.get(project)
			val pending = server.requestProject("celvi/projects") { it.projects(JsonObject()) }
			val (result, _) = server.await(pending, 30000) ?: return@addRequest
			val hadSolution = solutionProjects.isNotEmpty()
			projects = parse(result ?: return@addRequest)
			ApplicationManager.getApplication().invokeLater({
				update()
				if (!hadSolution)
					CelviExplorer.tryGetInstance(project)?.expandSolution()
			}, project.disposed)
		}, 300)
	}

	private fun update() {
		attachOutsideProjects()
		SolutionExplorerViewPane.tryGetInstance(project)?.updateFromRoot(true)
		CelviExplorer.tryGetInstance(project)?.updateFromRoot(true)
	}

	private fun attachOutsideProjects() {
		val base = project.basePath?.let { Path.of(it).normalize() } ?: return
		if (!project.isDirectorySolution)
			return

		val updater = WorkspaceUserModelUpdater.getInstance(project)
		val targets = projects.flatMap { it.references }.filter { it.exists }.map { it.target }
		val folders = (targets + solutionProjects.map { it.path })
			.mapNotNull { it.parent }
			.filter { !it.startsWith(base) }
			.distinct()

		for (folder in folders) {
			val file = folder.toFile()
			if (updater.contains(file) != true && !updater.isAttachedFolder(file))
				updater.attachFolder(file)
		}
	}

	fun virtualFile(path: Path): VirtualFile? = LocalFileSystem.getInstance().findFileByNioFile(path)

	override fun dispose() {
	}
}
