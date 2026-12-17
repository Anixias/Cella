package com.anixias.celvi.server

import com.anixias.celvi.CelviFileType
import com.anixias.celvi.CelpFileType
import com.anixias.celvi.CelsFileType
import com.anixias.celvi.run.CelviProjects
import com.anixias.celvi.run.CelviRunConfiguration
import com.google.gson.JsonArray
import com.google.gson.JsonObject
import com.intellij.execution.RunManager
import com.intellij.execution.RunManagerListener
import com.intellij.execution.RunnerAndConfigurationSettings
import com.intellij.execution.configurations.PathEnvironmentVariableUtil
import com.intellij.notification.NotificationGroupManager
import com.intellij.notification.NotificationType
import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ReadAction
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.service
import com.intellij.openapi.diagnostic.logger
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.colors.EditorColorsListener
import com.intellij.openapi.editor.colors.EditorColorsManager
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.progress.ProgressManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.io.FileUtil
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.vfs.VirtualFileManager
import com.intellij.openapi.vfs.newvfs.BulkFileListener
import com.intellij.openapi.vfs.newvfs.events.VFileContentChangeEvent
import com.intellij.openapi.vfs.newvfs.events.VFileCreateEvent
import com.intellij.openapi.vfs.newvfs.events.VFileDeleteEvent
import com.intellij.openapi.vfs.newvfs.events.VFileEvent
import com.intellij.util.concurrency.AppExecutorUtil
import java.io.File
import java.net.URI
import java.nio.file.Path
import java.util.concurrent.CompletableFuture
import java.util.concurrent.CompletionException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import org.eclipse.lsp4j.ClientCapabilities
import org.eclipse.lsp4j.CodeActionCapabilities
import org.eclipse.lsp4j.CodeActionResolveSupportCapabilities
import org.eclipse.lsp4j.CompletionCapabilities
import org.eclipse.lsp4j.CompletionItemCapabilities
import org.eclipse.lsp4j.Diagnostic
import org.eclipse.lsp4j.DidChangeTextDocumentParams
import org.eclipse.lsp4j.DidChangeWatchedFilesParams
import org.eclipse.lsp4j.DidCloseTextDocumentParams
import org.eclipse.lsp4j.DidOpenTextDocumentParams
import org.eclipse.lsp4j.DocumentSymbolParams
import org.eclipse.lsp4j.FileChangeType
import org.eclipse.lsp4j.FileEvent
import org.eclipse.lsp4j.HoverCapabilities
import org.eclipse.lsp4j.InitializeParams
import org.eclipse.lsp4j.InitializedParams
import org.eclipse.lsp4j.MessageActionItem
import org.eclipse.lsp4j.MessageParams
import org.eclipse.lsp4j.Position
import org.eclipse.lsp4j.PublishDiagnosticsParams
import org.eclipse.lsp4j.Range
import org.eclipse.lsp4j.SemanticTokensLegend
import org.eclipse.lsp4j.SemanticTokensWorkspaceCapabilities
import org.eclipse.lsp4j.ShowMessageRequestParams
import org.eclipse.lsp4j.TextDocumentClientCapabilities
import org.eclipse.lsp4j.TextDocumentContentChangeEvent
import org.eclipse.lsp4j.TextDocumentIdentifier
import org.eclipse.lsp4j.TextDocumentPositionParams
import org.eclipse.lsp4j.TextDocumentItem
import org.eclipse.lsp4j.VersionedTextDocumentIdentifier
import org.eclipse.lsp4j.ResourceOperationKind
import org.eclipse.lsp4j.WorkspaceClientCapabilities
import org.eclipse.lsp4j.WorkspaceEditCapabilities
import org.eclipse.lsp4j.WorkspaceFolder
import org.eclipse.lsp4j.jsonrpc.ResponseErrorException
import org.eclipse.lsp4j.jsonrpc.services.JsonNotification
import org.eclipse.lsp4j.jsonrpc.services.JsonRequest
import org.eclipse.lsp4j.launch.LSPLauncher
import org.eclipse.lsp4j.services.LanguageClient
import org.eclipse.lsp4j.services.LanguageServer

@Service(Service.Level.PROJECT)
class CelviServer(private val project: Project) : Disposable {
	companion object {
		private val log = logger<CelviServer>()
		
		fun get(project: Project): CelviServer = project.service()
		
		fun isCelvi(file: VirtualFile?) = file?.fileType in setOf(CelviFileType, CelpFileType, CelsFileType)
		
		fun uriOf(file: VirtualFile): String = Path.of(file.path).toUri().toString()
		
		fun keyOf(uri: String): String = try {
			val path = Path.of(URI(uri)).toString()
			if (File.separatorChar == '\\') path.lowercase() else path
		} catch (_: Exception) {
			uri
		}
	}
	
	private class Connection(
		val process: Process,
		val server: CelviLanguageServer,
		val legend: SemanticTokensLegend?,
		val requests: Set<String>,
		val libraryRoots: List<String>)
	
	private val sender = AppExecutorUtil.createBoundedApplicationPoolExecutor("Celvi language server", 1)
	private val documents = ConcurrentHashMap<String, Pair<Document, Int>>()
	private val checkedVersions = ConcurrentHashMap<String, Int>()
	private var connection: Connection? = null
	private var hasReportedProblem = false
	private var configuration: JsonObject? = null
	
	val highlighter = CelviSemanticHighlighter(project, this)
	private val painter = CelviDiagnosticsPainter(project)
	
	init {
		ApplicationManager.getApplication().messageBus.connect(this)
			.subscribe(EditorColorsManager.TOPIC, EditorColorsListener { repaint() })
		
		project.messageBus.connect(this).subscribe(RunManagerListener.TOPIC, object : RunManagerListener {
			override fun runConfigurationSelected(settings: RunnerAndConfigurationSettings?) = configure()
			
			override fun runConfigurationChanged(settings: RunnerAndConfigurationSettings) = configure()
			
			override fun runConfigurationRemoved(settings: RunnerAndConfigurationSettings) = configure()
		})
		
		project.messageBus.connect(this).subscribe(VirtualFileManager.VFS_CHANGES, object : BulkFileListener {
			override fun after(events: List<VFileEvent>) {
				val changes = events.filter { affectsSources(it) && !isOpenContentChange(it) }.map {
					FileEvent(Path.of(it.path).toUri().toString(), when (it) {
						is VFileCreateEvent -> FileChangeType.Created
						is VFileDeleteEvent -> FileChangeType.Deleted
						else -> FileChangeType.Changed
					})
				}
				
				if (changes.isEmpty())
					return
				
				ApplicationManager.getApplication().invokeLater({ followMovedDocuments() }, project.disposed)
				sender.execute {
					connection?.takeIf { it.process.isAlive }?.server?.workspaceService
						?.didChangeWatchedFiles(DidChangeWatchedFilesParams(changes))
				}
			}
		})
	}
	
	private fun isOpenContentChange(event: VFileEvent) =
		event is VFileContentChangeEvent && documents.containsKey(uriOf(event.file))
	
	private fun affectsSources(event: VFileEvent) = event.file?.isDirectory == true ||
		event.path.endsWith(".ce", ignoreCase = true) || CelviProjects.isProjectOrSolution(event.path)
	
	private fun followMovedDocuments() {
		for ((uri, entry) in documents.entries.toList()) {
			val file = FileDocumentManager.getInstance().getFile(entry.first) ?: continue
			if (uriOf(file) == uri)
				continue
			
			documents.remove(uri)
			sender.execute {
				connection?.server?.textDocumentService?.didClose(DidCloseTextDocumentParams(TextDocumentIdentifier(uri)))
			}
			
			if (isCelvi(file))
				open(entry.first, file)
		}
	}
	
	val legend: SemanticTokensLegend?
		get() = connection?.legend
	
	fun <T> request(method: String? = null, call: (CelviLanguageServer) -> CompletableFuture<T>): CompletableFuture<T?> {
		val result = CompletableFuture<T?>()
		sender.execute {
			if (result.isDone)
				return@execute
			
			val server = connect()?.server
			if (server == null || method != null && connection?.requests?.contains(method) != true) {
				result.complete(null)
				return@execute
			}
			
			try {
				val pending = call(server)
				result.whenComplete { _, _ ->
					if (result.isCancelled)
						pending.cancel(true)
				}
				
				pending.whenComplete { value, error ->
					if (error != null)
						result.complete(null)
					else
						result.complete(value)
				}
			} catch (exception: Exception) {
				log.warn(exception)
				result.complete(null)
			}
		}
		
		return result
	}

	fun <T> requestProject(method: String, call: (CelviLanguageServer) -> CompletableFuture<T>):
		CompletableFuture<Pair<T?, String?>?> =
		request<Pair<T?, String?>?>(method) { server ->
			call(server).handle<Pair<T?, String?>?> { value, error ->
				val cause = (error as? CompletionException)?.cause ?: error
				value to (cause as? ResponseErrorException)?.responseError?.message
			}
		}

	fun <T> await(future: CompletableFuture<T?>, milliseconds: Long = 3000): T? {
		val deadline = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(milliseconds)
		try {
			while (true) {
				ProgressManager.checkCanceled()
				try {
					return future.get(10, TimeUnit.MILLISECONDS)
				} catch (_: TimeoutException) {
					if (System.nanoTime() >= deadline)
						return null
				} catch (_: Exception) {
					return null
				}
			}
		} finally {
			future.cancel(true)
		}
	}
	
	fun open(document: Document, file: VirtualFile) {
		val uri = uriOf(file)
		if (documents.putIfAbsent(uri, document to 1) != null)
			return

		checkedVersions.remove(uri)
		val text = document.text
		sender.execute {
			connect()?.server?.textDocumentService?.didOpen(
				DidOpenTextDocumentParams(TextDocumentItem(uri, languageOf(uri), 1, text)))
		}
		
		highlighter.request(document, uri, 1)
	}
	
	fun change(document: Document) {
		val file = FileDocumentManager.getInstance().getFile(document) ?: return
		val uri = uriOf(file)
		val version = (documents[uri]?.second ?: return) + 1
		documents[uri] = document to version
		val text = document.text
		sender.execute {
			connect()?.server?.textDocumentService?.didChange(
				DidChangeTextDocumentParams(VersionedTextDocumentIdentifier(uri, version),
					listOf(TextDocumentContentChangeEvent(text))))
		}
		
		highlighter.request(document, uri, version)
	}
	
	fun close(file: VirtualFile) {
		val uri = uriOf(file)
		if (documents.remove(uri) == null)
			return

		checkedVersions.remove(uri)
		sender.execute {
			connection?.server?.textDocumentService?.didClose(DidCloseTextDocumentParams(TextDocumentIdentifier(uri)))
		}
	}
	
	fun versionOf(uri: String) = documents[uri]?.second

	fun markChecked(uri: String, version: Int) {
		checkedVersions[uri] = version
	}

	fun isChecked(file: VirtualFile): Boolean {
		val uri = uriOf(file)
		val version = documents[uri]?.second ?: return true
		return checkedVersions[uri] == version
	}
	
	fun isLibraryFile(file: VirtualFile) =
		connection?.libraryRoots?.any { FileUtil.isAncestor(it, file.path, false) } == true
	
	private fun activeConfiguration(): JsonObject {
		val selected = RunManager.getInstance(project).selectedConfiguration?.configuration as? CelviRunConfiguration
		return JsonObject().apply {
			addProperty("release", selected?.options?.release == true)
			add("flags", JsonObject().apply {
				for ((name, value) in selected?.flags.orEmpty())
					addProperty(name, value)
			})
		}
	}
	
	private fun configure() {
		val active = activeConfiguration()
		sender.execute {
			if (active == configuration)
				return@execute
			
			configuration = active
			connection?.takeIf { it.process.isAlive }?.server?.configuration(active)
		}
	}

	fun position(document: Document, offset: Int): Position {
		val line = document.getLineNumber(offset)
		return Position(line, offset - document.getLineStartOffset(line))
	}
	
	fun restart() {
		sender.execute {
			disconnect()
			hasReportedProblem = false
			for (entry in documents.values)
				ApplicationManager.getApplication().invokeLater({ reopen(entry.first) }, project.disposed)
		}
	}
	
	private fun reopen(document: Document) {
		val file = FileDocumentManager.getInstance().getFile(document) ?: return
		documents.remove(uriOf(file))
		open(document, file)
	}
	
	private fun repaint() {
		for ((uri, entry) in documents)
			highlighter.request(entry.first, uri, entry.second)
	}
	
	private fun languageOf(uri: String) = if (CelviProjects.isProjectOrSolution(uri)) "celvi-project" else "celvi"
	
	private fun reopenDocuments(server: CelviLanguageServer) {
		CelviProblems.get(project).clear()
		ApplicationManager.getApplication().invokeLater({
			for ((document, _) in documents.values)
				painter.paint(document, emptyList())
		}, project.disposed)
		
		checkedVersions.clear()
		for ((uri, entry) in documents) {
			val (document, version) = entry
			val text = ReadAction.compute<String, Throwable> { document.text }
			server.textDocumentService.didOpen(DidOpenTextDocumentParams(TextDocumentItem(uri, languageOf(uri), version,
				text)))
			highlighter.request(document, uri, version)
		}
	}
	
	private fun connect(): Connection? {
		val isReconnecting = connection != null
		connection?.let {
			if (it.process.isAlive)
				return it
			
			connection = null
		}
		
		val command = findCommand() ?: return null
		var started: Process? = null
		return try {
			val process = ProcessBuilder(command).redirectError(ProcessBuilder.Redirect.DISCARD)
				.apply { project.basePath?.let { directory(File(it)) } }
				.start()
			started = process
			val launcher = LSPLauncher.Builder<CelviLanguageServer>()
				.setLocalService(Client())
				.setRemoteInterface(CelviLanguageServer::class.java)
				.setInput(process.inputStream)
				.setOutput(process.outputStream)
				.create()
			launcher.startListening()
			val server = launcher.remoteProxy
			val root = project.basePath?.let { Path.of(it).toUri().toString() }
			val active = activeConfiguration().also { configuration = it }
			val result = server.initialize(InitializeParams().apply {
				processId = ProcessHandle.current().pid().toInt()
				initializationOptions = JsonObject().apply { add("configuration", active) }
				workspaceFolders = root?.let { listOf(WorkspaceFolder(it, project.name)) }
				capabilities = ClientCapabilities().apply {
					workspace = WorkspaceClientCapabilities().apply {
						semanticTokens = SemanticTokensWorkspaceCapabilities(true)
						workspaceEdit = WorkspaceEditCapabilities().apply {
							documentChanges = true
							resourceOperations = listOf(ResourceOperationKind.Create)
						}
					}
					textDocument = TextDocumentClientCapabilities().apply {
						completion = CompletionCapabilities(CompletionItemCapabilities(true).apply {
							labelDetailsSupport = true
						})
						hover = HoverCapabilities(listOf("plaintext"), false)
						codeAction = CodeActionCapabilities().apply {
							resolveSupport = CodeActionResolveSupportCapabilities(listOf("edit"))
						}
					}
					
					experimental = JsonObject().apply { addProperty("renameCommand", true) }
				}
			}).get(30, TimeUnit.SECONDS)
			server.initialized(InitializedParams())
			hasReportedProblem = false
			val experimental = result.capabilities.experimental as? JsonObject
			val requests = experimental?.get("requests")?.takeIf { it.isJsonArray }?.asJsonArray
				?.mapNotNull { request -> request.takeIf { it.isJsonPrimitive }?.asString }.orEmpty().toSet()
			val libraryRoots = experimental?.get("libraryRoots")?.takeIf { it.isJsonArray }?.asJsonArray
				?.mapNotNull { root -> root.takeIf { it.isJsonPrimitive }?.asString }.orEmpty()
			Connection(process, server, result.capabilities.semanticTokensProvider?.legend, requests, libraryRoots)
				.also {
					connection = it
					if (isReconnecting)
						reopenDocuments(server)
				}
		} catch (exception: Exception) {
			log.warn("Couldn't start ${command.joinToString(" ")}", exception)
			val exited = started?.takeIf { it.waitFor(1, TimeUnit.SECONDS) }
			started?.destroy()
			report("Celvi's language server didn't start", exited?.let {
				"'${command.joinToString(" ")}' stopped with exit code ${it.exitValue()}."
			} ?: "'${command.joinToString(" ")}' didn't respond.")
			null
		}
	}
	
	private fun report(title: String, content: String) {
		if (hasReportedProblem)
			return
		
		hasReportedProblem = true
		NotificationGroupManager.getInstance().getNotificationGroup("Celvi")
			.createNotification(title, content, NotificationType.WARNING)
			.notify(project)
	}
	
	private fun disconnect() {
		val current = connection ?: return
		connection = null
		try {
			current.server.shutdown().get(2, TimeUnit.SECONDS)
			current.server.exit()
		} catch (_: Exception) {
		}
		
		current.process.destroy()
	}
	
	private fun findCommand(): List<String>? {
		CelviSettings.instance.state.serverPath?.takeIf { File(it).isFile }?.let { return listOf(it) }
		val launcher = PathEnvironmentVariableUtil.findInPath("celvi")?.path
			?: PathEnvironmentVariableUtil.findInPath("celvi.exe")?.path
		
		if (launcher == null)
			report("Celvi not found", "Install Celvi, or set a language server in Settings | Languages & Frameworks | Celvi.")
		
		return launcher?.let { listOf(it, "lsp") }
	}
	
	private fun paintDiagnostics(uri: String, version: Int?, published: List<Diagnostic>) {
		val key = keyOf(uri)
		ApplicationManager.getApplication().invokeLater({
			val (document, current) = documents.entries.firstOrNull { keyOf(it.key) == key }?.value ?: return@invokeLater
			if (version == null || version == current)
				painter.paint(document, published)
		}, project.disposed)
	}
	
	private inner class Client : LanguageClient {
		override fun telemetryEvent(event: Any?) {
		}
		
		override fun publishDiagnostics(params: PublishDiagnosticsParams) {
			CelviProblems.get(project).publish(params.uri, params.diagnostics)
			paintDiagnostics(params.uri, params.version, params.diagnostics)
		}
		
		override fun showMessage(params: MessageParams) {
		}
		
		override fun showMessageRequest(params: ShowMessageRequestParams): CompletableFuture<MessageActionItem?> =
			CompletableFuture.completedFuture(null)
		
		override fun logMessage(params: MessageParams) {
			log.info(params.message)
		}
		
		override fun refreshSemanticTokens(): CompletableFuture<Void?> {
			repaint()
			return CompletableFuture.completedFuture(null)
		}
		
		@JsonNotification("celvi/pinChanged")
		fun pinChanged() = restart()
	}
	
	override fun dispose() {
		sender.execute { disconnect() }
		sender.shutdown()
	}
}

class CelviRunnable {
	var name = ""
	var range: Range? = null
	var main = false
}

class CelviDescription {
	var text = ""
	var documentation = ""
	var tokens: List<Int> = emptyList()
}

class CelviGlobal {
	var name = ""
	var debugName = ""
}

class CelviValue {
	var range: Range? = null
	var global: CelviGlobal? = null
}

interface CelviLanguageServer : LanguageServer {
	@JsonNotification("celvi/configuration")
	fun configuration(params: JsonObject)
	
	@JsonRequest("celvi/runnables")
	fun runnables(params: DocumentSymbolParams): CompletableFuture<List<CelviRunnable>>

	@JsonRequest("celvi/describe")
	fun describe(params: TextDocumentPositionParams): CompletableFuture<CelviDescription?>
	
	@JsonRequest("celvi/visibleGlobals")
	fun visibleGlobals(params: TextDocumentPositionParams): CompletableFuture<List<CelviGlobal>>
	
	@JsonRequest("celvi/valueAt")
	fun valueAt(params: TextDocumentPositionParams): CompletableFuture<CelviValue?>

	@JsonRequest("celvi/projects")
	fun projects(params: JsonObject): CompletableFuture<JsonArray>

	@JsonRequest("celvi/projectSettings")
	fun projectSettings(params: JsonObject): CompletableFuture<JsonObject>

	@JsonRequest("celvi/editProject")
	fun editProject(params: JsonObject): CompletableFuture<JsonObject>
}
