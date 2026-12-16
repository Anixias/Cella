package com.anixias.celvi.run

import com.anixias.celvi.CelviFileType
import com.anixias.celvi.CelviIcons
import com.anixias.celvi.server.CelviGlobal
import com.anixias.celvi.server.CelviServer
import com.intellij.execution.BeforeRunTask
import com.intellij.execution.BeforeRunTaskProvider
import com.intellij.execution.ExecutionException
import com.intellij.execution.Executor
import com.intellij.execution.configurations.CommandLineState
import com.intellij.execution.configurations.ConfigurationFactory
import com.intellij.execution.configurations.GeneralCommandLine
import com.intellij.execution.configurations.RunConfiguration
import com.intellij.execution.configurations.RunConfigurationBase
import com.intellij.execution.configurations.RunConfigurationOptions
import com.intellij.execution.configurations.RunProfile
import com.intellij.execution.configurations.RunProfileState
import com.intellij.execution.configurations.RunnerSettings
import com.intellij.execution.configurations.RuntimeConfigurationError
import com.intellij.execution.configurations.SimpleConfigurationType
import com.intellij.execution.executors.DefaultDebugExecutor
import com.intellij.execution.filters.TextConsoleBuilderFactory
import com.intellij.execution.process.KillableColoredProcessHandler
import com.intellij.execution.process.ProcessEvent
import com.intellij.execution.process.ProcessHandler
import com.intellij.execution.process.ProcessListener
import com.intellij.execution.process.ProcessTerminatedListener
import com.intellij.execution.runners.ExecutionEnvironment
import com.intellij.execution.runners.GenericProgramRunner
import com.intellij.execution.ui.RunContentDescriptor
import com.intellij.openapi.actionSystem.DataContext
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.runReadActionBlocking
import com.intellij.openapi.diagnostic.logger
import com.intellij.openapi.editor.Document
import com.intellij.openapi.fileChooser.FileChooserDescriptorFactory
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.options.SettingsEditor
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Expirable
import com.intellij.openapi.util.Key
import com.intellij.openapi.util.NotNullLazyValue
import com.intellij.openapi.util.SystemInfo
import com.intellij.openapi.util.TextRange
import com.intellij.ui.dsl.builder.AlignX
import com.intellij.ui.dsl.builder.bindSelected
import com.intellij.ui.dsl.builder.bindText
import com.intellij.ui.dsl.builder.panel
import com.intellij.util.execution.ParametersListUtil
import com.intellij.xdebugger.XDebugProcess
import com.intellij.xdebugger.XDebugProcessStarter
import com.intellij.xdebugger.XDebugSession
import com.intellij.xdebugger.XDebuggerManager
import com.intellij.xdebugger.XExpression
import com.intellij.xdebugger.XSourcePosition
import com.intellij.xdebugger.evaluation.ExpressionInfo
import com.jetbrains.cidr.execution.TrivialRunParameters
import com.jetbrains.cidr.execution.debugger.CidrDebugProcess
import com.jetbrains.cidr.execution.debugger.CidrDebuggerLanguageSupport
import com.jetbrains.cidr.execution.debugger.CidrEvaluator
import com.jetbrains.cidr.execution.debugger.CidrLocalDebugProcess
import com.jetbrains.cidr.execution.debugger.CidrStackFrame
import com.jetbrains.cidr.execution.debugger.backend.DebuggerDriver
import com.jetbrains.cidr.execution.debugger.backend.LLValue
import com.jetbrains.cidr.execution.debugger.backend.lldb.LLDBDriver
import com.jetbrains.cidr.execution.debugger.backend.lldb.LLDBDriverConfiguration
import com.jetbrains.cidr.execution.debugger.breakpoints.CidrLineBreakpointFileTypesProvider
import com.jetbrains.cidr.execution.debugger.evaluation.CidrDebuggerTypesHelper
import com.jetbrains.cidr.execution.debugger.evaluation.CidrEvaluatedValue
import java.io.File
import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import org.eclipse.lsp4j.Position
import org.eclipse.lsp4j.Range
import org.eclipse.lsp4j.TextDocumentIdentifier
import org.eclipse.lsp4j.TextDocumentPositionParams
import org.jetbrains.concurrency.AsyncPromise
import org.jetbrains.concurrency.Promise
import org.jetbrains.concurrency.resolvedPromise

class CelviConfigurationType : SimpleConfigurationType(
	"CelviProgram", "Celvi", "Runs a Celvi program", NotNullLazyValue.createValue { CelviIcons.FILE }) {
	override fun createTemplateConfiguration(project: Project): RunConfiguration =
		CelviRunConfiguration(project, this)
}

class CelviRunOptions : RunConfigurationOptions() {
	var project by string("")
	var entry by string("")
	var arguments by string("")
	var release by property(false)
	var flags by string("")
}

class CelviRunConfiguration(project: Project, factory: ConfigurationFactory) :
	RunConfigurationBase<CelviRunOptions>(project, factory, "Celvi") {
	public override fun getOptions() = super.getOptions() as CelviRunOptions
	
	override fun getOptionsClass() = CelviRunOptions::class.java
	
	override fun getConfigurationEditor(): SettingsEditor<out RunConfiguration> = CelviRunEditor()
	
	val projectPath: Path?
		get() = options.project?.takeIf { it.isNotBlank() }?.let { Path.of(it) }
	
	val entry: String?
		get() = options.entry?.takeIf { it.isNotBlank() }

	val flags: Map<String, Boolean>
		get() = parseFlags(options.flags.orEmpty()) ?: emptyMap()

	override fun checkConfiguration() {
		val celp = projectPath ?: throw RuntimeConfigurationError("Choose a project to run")
		if (!Files.isRegularFile(celp))
			throw RuntimeConfigurationError("'$celp' doesn't exist")

		if (parseFlags(options.flags.orEmpty()) == null)
			throw RuntimeConfigurationError("Flags must be 'name', 'name=true' or 'name=false'")

		if (entry == null && !CelviProjects.isExecutable(celp))
			throw RuntimeConfigurationError("'${CelviProjects.name(celp)}' isn't an executable project")
	}
	
	fun createCommandLine(): GeneralCommandLine {
		val celp = projectPath ?: throw ExecutionException("Choose a project to run")
		val program = CelviBuild.lastOutput(celp, entry)
			?: throw ExecutionException("Build '${CelviProjects.name(celp)}' before running it")
		
		return GeneralCommandLine(program.toString())
			.withParameters(ParametersListUtil.parse(options.arguments.orEmpty()))
			.withWorkDirectory(celp.parent.toFile())
			.withParentEnvironmentType(GeneralCommandLine.ParentEnvironmentType.CONSOLE)
	}
	
	override fun getState(executor: Executor, environment: ExecutionEnvironment): RunProfileState =
		object : CommandLineState(environment) {
			override fun startProcess(): ProcessHandler {
				val handler = KillableColoredProcessHandler(createCommandLine())
				ProcessTerminatedListener.attach(handler)
				return handler
			}
		}
}

internal fun parseFlags(text: String): Map<String, Boolean>? {
	val flags = linkedMapOf<String, Boolean>()
	for (entry in text.split(' ', ',', '\t').filter { it.isNotEmpty() }) {
		val name = entry.substringBefore('=')
		val value = when (entry.substringAfter('=', "true")) {
			"true" -> true
			"false" -> false
			else -> return null
		}

		if (name.isEmpty())
			return null

		flags[name] = value
	}

	return flags
}

class CelviRunEditor : SettingsEditor<CelviRunConfiguration>() {
	private var project = ""
	private var entry = ""
	private var arguments = ""
	private var release = false
	private var flags = ""
	
	private val panel = panel {
		row("Project:") {
			textFieldWithBrowseButton(FileChooserDescriptorFactory.createSingleFileDescriptor("celp"))
				.bindText(::project)
				.align(AlignX.FILL)
		}
		row("Function:") {
			textField()
				.bindText(::entry)
				.align(AlignX.FILL)
		}
		row("Arguments:") {
			textField()
				.bindText(::arguments)
				.align(AlignX.FILL)
		}
		row {
			checkBox("Release build")
				.bindSelected(::release)
		}
		row("Flags:") {
			textField()
				.bindText(::flags)
				.align(AlignX.FILL)
				.comment("name=true or name=false, separated by spaces")
		}
	}

	override fun resetEditorFrom(configuration: CelviRunConfiguration) {
		project = configuration.options.project.orEmpty()
		entry = configuration.options.entry.orEmpty()
		arguments = configuration.options.arguments.orEmpty()
		release = configuration.options.release
		flags = configuration.options.flags.orEmpty()
		panel.reset()
	}

	override fun applyEditorTo(configuration: CelviRunConfiguration) {
		panel.apply()
		configuration.options.project = project
		configuration.options.entry = entry
		configuration.options.arguments = arguments
		configuration.options.release = release
		configuration.options.flags = flags
	}
	
	override fun createEditor() = panel
}

class CelviBuildTask : BeforeRunTask<CelviBuildTask>(CelviBuildTaskProvider.ID)

class CelviBuildTaskProvider : BeforeRunTaskProvider<CelviBuildTask>() {
	companion object {
		val ID = Key.create<CelviBuildTask>("Celvi.Build")
	}
	
	override fun getId() = ID
	
	override fun getName() = "Build Celvi project"
	
	override fun getIcon() = CelviIcons.PROJECT
	
	override fun createTask(configuration: RunConfiguration) =
		if (configuration is CelviRunConfiguration) CelviBuildTask().apply { isEnabled = true } else null
	
	override fun executeTask(context: DataContext, configuration: RunConfiguration, environment: ExecutionEnvironment,
		task: CelviBuildTask): Boolean {
		val celvi = configuration as? CelviRunConfiguration ?: return false
		val celp = celvi.projectPath ?: return false
		ApplicationManager.getApplication().invokeAndWait { FileDocumentManager.getInstance().saveAllDocuments() }
		return CelviBuild.build(environment.project, celp, celvi.options.release, celvi.entry, celvi.flags).succeeded
	}
}

class CelviDebugRunner : GenericProgramRunner<RunnerSettings>() {
	override fun getRunnerId() = "CelviDebugRunner"
	
	override fun canRun(executorId: String, profile: RunProfile) =
		executorId == DefaultDebugExecutor.EXECUTOR_ID && profile is CelviRunConfiguration
	
	override fun doExecute(state: RunProfileState, environment: ExecutionEnvironment): RunContentDescriptor {
		val configuration = environment.runProfile as CelviRunConfiguration
		val parameters = TrivialRunParameters(CelviDriverConfiguration(), configuration.createCommandLine())
		val consoleBuilder = TextConsoleBuilderFactory.getInstance().createBuilder(environment.project)
		return XDebuggerManager.getInstance(environment.project).startSession(environment, object : XDebugProcessStarter() {
			override fun start(session: XDebugSession): XDebugProcess {
				val process = CidrLocalDebugProcess(parameters, session, consoleBuilder)
				ProcessTerminatedListener.attach(process.processHandler, environment.project)
				process.start()
				return process
			}
		}).runContentDescriptor
	}
}

class CelviBreakpointFileTypes : CidrLineBreakpointFileTypesProvider {
	override fun getFileTypes() = setOf(CelviFileType)
}

class CelviDebuggerLanguageSupport : CidrDebuggerLanguageSupport() {
	override fun createTypesHelper(process: CidrDebugProcess) = CelviDebuggerTypesHelper(process)
	
	override fun createDebuggerTypesHelper(process: CidrDebugProcess) = CelviDebuggerTypesHelper(process)
	
	override fun createEvaluator(frame: CidrStackFrame) = CelviEvaluator(frame)
}

class CelviEvaluator(frame: CidrStackFrame) : CidrEvaluator(frame) {
	private val hoveredGlobals = ConcurrentHashMap<String, String>()
	
	override fun getExpressionInfoAtOffsetAsync(project: Project, document: Document, offset: Int,
		sideEffectsAllowed: Boolean): Promise<ExpressionInfo?> {
		val file = FileDocumentManager.getInstance().getFile(document) ?: return resolvedPromise(null)
		val server = CelviServer.get(project)
		val parameters = runReadActionBlocking {
			TextDocumentPositionParams(TextDocumentIdentifier(CelviServer.uriOf(file)), server.position(document, offset))
		}
		
		val promise = AsyncPromise<ExpressionInfo?>()
		server.request("celvi/valueAt") { it.valueAt(parameters) }.whenComplete { value, _ ->
			val range = value?.range
			promise.setResult(if (range == null) null else runReadActionBlocking { describe(document, range, value.global) })
		}
		
		return promise
	}
	
	private fun describe(document: Document, range: Range, global: CelviGlobal?): ExpressionInfo? {
		if (range.end.line >= document.lineCount)
			return null
		
		val textRange = TextRange(document.getLineStartOffset(range.start.line) + range.start.character,
			document.getLineStartOffset(range.end.line) + range.end.character)
		
		if (global == null)
			return ExpressionInfo(textRange)
		
		val text = document.getText(textRange)
		hoveredGlobals[global.debugName] = text
		return ExpressionInfo(textRange, global.debugName, text)
	}
	
	override fun doEvaluate(driver: DebuggerDriver, position: XSourcePosition?, expression: XExpression):
		CidrEvaluatedValue {
		val helper = myFrame.process.getTypesHelper(myFrame) as? CelviDebuggerTypesHelper
		val global = helper?.findGlobal(driver, myFrame, expression.expression, hoveredGlobals[expression.expression])
			?: return super.doEvaluate(driver, position, expression)
		
		return CidrEvaluatedValue(global, myFrame.process, position, myFrame, expression.expression)
	}
	
}

class CelviDriverConfiguration : LLDBDriverConfiguration() {
	override fun isStaticVarsLoadingEnabled() = true
}

class CelviDebuggerTypesHelper(process: CidrDebugProcess) : CidrDebuggerTypesHelper(process) {
	private var windowsSymbols: WindowsSymbols? = null
	private var hasOpenedSymbols = false
	
	override fun filterLocalVariables(position: XSourcePosition?, variables: List<LLValue>, expirable: Expirable):
		CompletableFuture<List<LLValue>> = CompletableFuture.completedFuture(variables)
	
	override fun filterLocalVariables(frame: CidrStackFrame, position: XSourcePosition?, variables: List<LLValue>,
		expirable: Expirable): CompletableFuture<List<LLValue>> = myProcess.postCommand(expirable,
		CidrDebugProcess.DebuggerCommand { driver -> nameGlobals(driver, frame, variables) })
	
	private fun nameGlobals(driver: DebuggerDriver, frame: CidrStackFrame, variables: List<LLValue>): List<LLValue> {
		val locals = (driver as LLDBDriver).getVariables(frame.threadId, frame.frameIndex, false, false)
			.mapTo(HashSet()) { it.name }
		
		val visible = findVisibleGlobals(frame)
		return variables.mapNotNull { variable ->
			if (variable.name in locals)
				return@mapNotNull variable
			
			findDebugName(variable)?.let(visible::get)?.let { rename(variable, it) }
		}
	}
	
	fun findGlobal(driver: DebuggerDriver, frame: CidrStackFrame, expression: String, hovered: String?): LLValue? {
		val lldb = driver as LLDBDriver
		val locals = lldb.getVariables(frame.threadId, frame.frameIndex, false, false).mapTo(HashSet()) { it.name }
		val (debugName, name) = when {
			hovered != null -> expression to hovered
			expression in locals -> return null
			else -> findVisibleGlobals(frame).entries.firstOrNull { it.value == expression }?.toPair() ?: return null
		}
		
		return lldb.getVariables(frame.threadId, frame.frameIndex, true, true)
			.filter { it.name !in locals }
			.firstOrNull { findDebugName(it) == debugName }
			?.let { rename(it, name) }
	}
	
	private fun findVisibleGlobals(frame: CidrStackFrame): Map<String, String> {
		val position = frame.sourcePosition ?: return emptyMap()
		val server = CelviServer.get(myProcess.project)
		val parameters = TextDocumentPositionParams(TextDocumentIdentifier(CelviServer.uriOf(position.file)),
			Position(position.line, 0))
		
		return server.await(server.request("celvi/visibleGlobals") { it.visibleGlobals(parameters) }).orEmpty()
			.associate { it.debugName to it.name }
	}
	
	private fun rename(variable: LLValue, name: String) = LLValue(name, variable.type, variable.displayType,
		variable.address, variable.typeClass, variable.referenceExpression, variable.fullExpression)
		.also { variable.copyUserDataTo(it) }
	
	private fun findDebugName(variable: LLValue): String? {
		if (!SystemInfo.isWindows)
			return variable.name.removePrefix("::")
		
		val address = variable.address ?: return null
		return openWindowsSymbols()?.dataNameAt(address)
	}
	
	private fun openWindowsSymbols(): WindowsSymbols? {
		if (hasOpenedSymbols)
			return windowsSymbols
		
		hasOpenedSymbols = true
		val executable = myProcess.runParameters.installer.executableFile.toPath().toAbsolutePath()
		val debugger = ProcessHandle.of(myProcess.localDebuggerPid ?: return null).orElse(null) ?: return null
		val program = debugger.descendants()
			.filter { child -> child.info().command().map { Path.of(it) == executable }.orElse(false) }
			.findFirst().orElse(null)
		
		if (program == null) {
			logger<CelviDebuggerTypesHelper>().info("No '$executable' process found under debugger ${debugger.pid()}")
			return null
		}
		
		windowsSymbols = WindowsSymbols.open(program.pid(), executable.parent.toString())?.also { symbols ->
			myProcess.processHandler.addProcessListener(object : ProcessListener {
				override fun processTerminated(event: ProcessEvent) = symbols.close()
			})
		}
		
		return windowsSymbols
	}
}
