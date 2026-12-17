package com.anixias.celvi.server

import com.anixias.celvi.CelpFileType
import com.anixias.celvi.CelsFileType
import com.anixias.celvi.highlighting.CelviColors
import com.anixias.celvi.highlighting.CelviHighlighter
import com.anixias.celvi.lexer.CelviScanner
import com.intellij.codeInsight.daemon.DaemonCodeAnalyzer
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.colors.EditorColorsManager
import com.intellij.openapi.editor.colors.TextAttributesKey
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.editor.impl.DocumentMarkupModel
import com.intellij.openapi.editor.markup.HighlighterLayer
import com.intellij.openapi.editor.markup.HighlighterTargetArea
import com.intellij.openapi.editor.markup.MarkupModel
import com.intellij.openapi.editor.markup.RangeHighlighter
import com.intellij.openapi.editor.markup.TextAttributes
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Key
import com.intellij.openapi.util.TextRange
import com.intellij.psi.PsiDocumentManager
import com.intellij.ui.ColorUtil
import org.eclipse.lsp4j.DocumentSymbolParams
import org.eclipse.lsp4j.SemanticTokensParams
import org.eclipse.lsp4j.TextDocumentIdentifier
import java.util.concurrent.CompletableFuture

class CelviSemanticHighlighter(private val project: Project, private val server: CelviServer) {
	private val highlightersKey = Key.create<List<RangeHighlighter>>("celvi.semantic.highlighters")
	private val pendingKey = Key.create<CompletableFuture<*>>("celvi.semantic.pending")

	companion object {
		private const val DOCUMENTATION_FADE = 0.35
		
		private val runnablesKey = Key.create<List<RunnableFunction>>("celvi.runnables")
		
		fun runnableAt(document: Document, range: TextRange) = document.getUserData(runnablesKey)
			?.firstOrNull { it.start == range.startOffset && it.end == range.endOffset }
		
		fun colorOf(type: String, modifiers: Set<String>, text: String): TextAttributesKey? = when (type) {
			"struct" -> if ("own" in modifiers) CelviColors.OWN_RECORD else CelviColors.RECORD
			
			"enum" -> if ("own" in modifiers) CelviColors.OWN_ENUM else CelviColors.ENUM
			"interface" -> CelviColors.TRAIT
			"typeParameter" -> CelviColors.TYPE_PARAMETER
			"type" -> CelviColors.TYPE
			"function" -> CelviColors.FUNCTION
			"method" -> CelviColors.METHOD
			"parameter" -> CelviColors.PARAMETER
			"variable" -> when {
				"static" in modifiers && "readonly" in modifiers -> CelviColors.CONSTANT
				"static" in modifiers -> CelviColors.GLOBAL_VARIABLE
				"readonly" in modifiers -> CelviColors.LOCAL_VALUE
				else -> CelviColors.LOCAL_VARIABLE
			}
			
			"property" -> if ("accessor" in modifiers) CelviColors.PROPERTY else CelviColors.FIELD
			"enumMember" -> CelviColors.ENUM_CASE
			"namespace" -> CelviColors.MODULE
			"label" -> CelviColors.LABEL
			"documentationTag" -> CelviColors.DOC_TAG
			"keyword" -> when {
				"defaultLibrary" in modifiers -> CelviColors.BUILTIN_TYPE
				else -> CelviScanner.keywordCategory(text)?.let(CelviHighlighter::colorOf)
					?: CelviColors.MODIFIER_KEYWORD
			}
			else -> null
		}
	}
	
	fun request(document: Document, uri: String, version: Int) {
		val pending = server.request {
			it.textDocumentService.semanticTokensFull(SemanticTokensParams(TextDocumentIdentifier(uri)))
		}
		
		document.getUserData(pendingKey)?.cancel(true)
		document.putUserData(pendingKey, pending)
		pending.thenAccept { tokens ->
			if (tokens != null)
				server.markChecked(uri, version)

			val data = tokens?.data ?: return@thenAccept
			ApplicationManager.getApplication().invokeLater({ apply(document, uri, version, data) }, project.disposed)
		}
	}
	
	private fun apply(document: Document, uri: String, version: Int, data: List<Int>) {
		if (server.versionOf(uri) != version)
			return
		
		val legend = server.legend ?: return
		val isProject = FileDocumentManager.getInstance().getFile(document)?.fileType in setOf(CelpFileType, CelsFileType)
		val markup = DocumentMarkupModel.forDocument(document, project, true)
		val existing = HashMap<Span, ArrayDeque<RangeHighlighter>>()
		for (highlighter in document.getUserData(highlightersKey).orEmpty())
			if (highlighter.isValid)
				existing.getOrPut(Span.of(highlighter)) { ArrayDeque() } += highlighter
		
		val kept = ArrayList<RangeHighlighter>(data.size / 5)
		var line = 0
		var character = 0
		for (index in data.indices step 5) {
			if (index + 4 >= data.size)
				break
			
			line += data[index]
			character = if (data[index] == 0) character + data[index + 1] else data[index + 1]
			if (line >= document.lineCount)
				break
			
			val start = document.getLineStartOffset(line) + character
			val end = start + data[index + 2]
			if (end > document.getLineEndOffset(line))
				continue
			
			val type = legend.tokenTypes.getOrNull(data[index + 3]) ?: continue
			val modifiers = legend.tokenModifiers.filterIndexed { bit, _ -> data[index + 4] and (1 shl bit) != 0 }.toSet()
			val key = (if (isProject && type == "property") CelviColors.PROJECT_SETTING else colorOf(type, modifiers,
				document.charsSequence.subSequence(start, end).toString())) ?: continue
			val span = if ("documentation" in modifiers) Span(start, end, null, fade(key))
				else Span(start, end, key, null)
			kept += existing[span]?.removeFirstOrNull() ?: span.add(markup)
		}
		
		for (stale in existing.values.flatten())
			markup.removeHighlighter(stale)
		
		document.putUserData(highlightersKey, kept)
		requestRunnables(document, uri, version)
	}
	
	private fun requestRunnables(document: Document, uri: String, version: Int) {
		server.request("celvi/runnables") { it.runnables(DocumentSymbolParams(TextDocumentIdentifier(uri))) }
			.thenAccept { runnables ->
				ApplicationManager.getApplication().invokeLater({ applyRunnables(document, uri, version, runnables.orEmpty()) },
					project.disposed)
			}
	}
	
	private fun applyRunnables(document: Document, uri: String, version: Int, runnables: List<CelviRunnable>) {
		if (server.versionOf(uri) != version)
			return
		
		val found = runnables.mapNotNull { runnable ->
			val range = runnable.range ?: return@mapNotNull null
			if (range.start.line >= document.lineCount || range.end.line >= document.lineCount)
				return@mapNotNull null
			
			RunnableFunction(document.getLineStartOffset(range.start.line) + range.start.character,
				document.getLineStartOffset(range.end.line) + range.end.character, runnable.name, runnable.main)
		}
		
		if (document.getUserData(runnablesKey) == found)
			return
		
		document.putUserData(runnablesKey, found)
		PsiDocumentManager.getInstance(project).getPsiFile(document)
			?.let { DaemonCodeAnalyzer.getInstance(project).restart(it) }
	}
	
	data class RunnableFunction(val start: Int, val end: Int, val name: String, val isMain: Boolean)
	
	private fun fade(key: TextAttributesKey): TextAttributes {
		val scheme = EditorColorsManager.getInstance().globalScheme
		return (scheme.getAttributes(key)?.clone() ?: TextAttributes()).apply {
			foregroundColor = ColorUtil.mix(foregroundColor ?: scheme.defaultForeground, scheme.defaultBackground,
				DOCUMENTATION_FADE)
		}
	}
	
	private data class Span(val start: Int, val end: Int, val key: TextAttributesKey?, val attributes: TextAttributes?) {
		fun add(markup: MarkupModel): RangeHighlighter = if (key != null)
			markup.addRangeHighlighter(key, start, end, LAYER, HighlighterTargetArea.EXACT_RANGE)
		else
			markup.addRangeHighlighter(start, end, LAYER, attributes, HighlighterTargetArea.EXACT_RANGE)
		
		companion object {
			private const val LAYER = HighlighterLayer.SYNTAX + 1
			
			fun of(highlighter: RangeHighlighter): Span {
				val key = highlighter.textAttributesKey
				return Span(highlighter.startOffset, highlighter.endOffset, key,
					if (key == null) highlighter.getTextAttributes(null) else null)
			}
		}
	}
}
