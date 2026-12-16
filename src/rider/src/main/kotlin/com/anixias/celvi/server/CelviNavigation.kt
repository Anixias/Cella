package com.anixias.celvi.server

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.CelpLanguage
import com.anixias.celvi.highlighting.CelviHighlighter
import com.anixias.celvi.lexer.CelviScanner
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.anixias.celvi.lexer.CelpToken
import com.anixias.celvi.lexer.CelpTokenTypes
import com.intellij.codeInsight.TargetElementEvaluatorEx
import com.intellij.codeInsight.TargetElementEvaluatorEx2
import com.intellij.codeInsight.daemon.impl.HighlightInfoType
import com.intellij.codeInsight.navigation.actions.GotoDeclarationHandler
import com.intellij.lang.annotation.AnnotationHolder
import com.intellij.lang.annotation.Annotator
import com.intellij.model.Pointer
import com.intellij.openapi.application.runReadActionBlocking
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.editor.EditorFactory
import com.intellij.openapi.editor.colors.TextAttributesKey
import com.intellij.openapi.editor.event.EditorMouseEvent
import com.intellij.openapi.editor.event.EditorMouseListener
import com.intellij.openapi.editor.event.EditorMouseMotionListener
import com.intellij.openapi.editor.richcopy.HtmlSyntaxInfoUtil
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Key
import com.intellij.openapi.util.text.StringUtil
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.platform.backend.documentation.DocumentationResult
import com.intellij.platform.backend.documentation.DocumentationTarget
import com.intellij.platform.backend.documentation.DocumentationTargetProvider
import com.intellij.platform.backend.presentation.TargetPresentation
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import com.intellij.psi.PsiManager
import com.intellij.psi.SmartPointerManager
import com.intellij.psi.util.PsiTreeUtil
import org.eclipse.lsp4j.DefinitionParams
import org.eclipse.lsp4j.Position
import org.eclipse.lsp4j.SemanticTokensLegend
import org.eclipse.lsp4j.TextDocumentIdentifier
import org.eclipse.lsp4j.TextDocumentPositionParams
import java.net.URI
import java.nio.file.Path

private val namedTokens = setOf(
	CelviToken.IDENTIFIER, CelviToken.BUILTIN_TYPE, CelviToken.OPERATOR, CelviToken.DOT,
	CelviToken.DECLARATION_KEYWORD, CelviToken.MODIFIER_KEYWORD
)

private val hoverTokens = setOf(CelviToken.IDENTIFIER, CelviToken.BUILTIN_TYPE, CelviToken.OPERATOR)

private val keywordTokens = setOf(CelviToken.CONTROL_KEYWORD, CelviToken.VALUE_KEYWORD, CelviToken.OPERATOR_KEYWORD)

private val operatorKeywords = setOf("panic", "for", "in")

private fun isKeywordName(element: PsiElement): Boolean {
	if (CelviTokenTypes.tokenOf(element.node?.elementType) !in keywordTokens)
		return false
	
	if (element.text in operatorKeywords)
		return true
	
	val previous = PsiTreeUtil.prevVisibleLeaf(element)?.node?.elementType
	val next = PsiTreeUtil.nextVisibleLeaf(element)?.node?.elementType
	return CelviTokenTypes.tokenOf(previous) == CelviToken.DOT || CelviTokenTypes.tokenOf(next) == CelviToken.COLON
}

private fun isHoverable(element: PsiElement) =
	CelviTokenTypes.tokenOf(element.node?.elementType) in hoverTokens || isKeywordName(element)

internal fun isNamed(element: PsiElement) =
	CelviTokenTypes.tokenOf(element.node?.elementType) in namedTokens || isKeywordName(element)

internal fun isProjectString(element: PsiElement) =
	element.language == CelpLanguage && CelpTokenTypes.tokenOf(element.node?.elementType) == CelpToken.STRING

private fun projectStringAt(file: PsiFile, offset: Int): PsiElement? = file.findElementAt(offset)?.takeIf(::isProjectString)

internal fun namedElementAt(file: PsiFile, offset: Int): PsiElement? =
	file.findElementAt(offset)?.takeIf(::isNamed)
		?: file.findElementAt(offset - 1)?.takeIf(::isNamed)

private val hoveredCharacterKey = Key.create<Int>("celvi.hoveredCharacter")

internal fun trackHoveredCharacter(editor: Editor) {
	editor.addEditorMouseMotionListener(object : EditorMouseMotionListener {
		override fun mouseMoved(event: EditorMouseEvent) {
			val point = event.mouseEvent.point
			val offset = editor.logicalPositionToOffset(editor.xyToLogicalPosition(point))
			val character = if (offset > 0 && point.x < editor.offsetToXY(offset).x) offset - 1 else offset
			editor.putUserData(hoveredCharacterKey, character)
		}
	})
	
	editor.addEditorMouseListener(object : EditorMouseListener {
		override fun mouseExited(event: EditorMouseEvent) = editor.putUserData(hoveredCharacterKey, null)
	})
}

private fun hoveredElementAt(file: PsiFile, offset: Int): PsiElement? {
	val document = file.viewProvider.document ?: return null
	val character = EditorFactory.getInstance().getEditors(document)
		.firstNotNullOfOrNull { it.getUserData(hoveredCharacterKey) }
		?.takeIf { it in offset - 1..offset } ?: return null
	
	return file.findElementAt(character)?.takeIf(::isNamed)
}

internal class CelviLocation(val file: VirtualFile, val offset: Int) {
	fun isAt(element: PsiElement) =
		element.containingFile?.virtualFile == file && element.textRange.startOffset == offset
}

internal fun locate(uri: String, position: Position): CelviLocation? {
	val file = LocalFileSystem.getInstance().findFileByNioFile(Path.of(URI(uri))) ?: return null
	val document = FileDocumentManager.getInstance().getDocument(file) ?: return null
	if (position.line >= document.lineCount)
		return null
	
	val lineStart = document.getLineStartOffset(position.line)
	return CelviLocation(file, (lineStart + position.character).coerceAtMost(document.getLineEndOffset(position.line)))
}

internal fun definitionsAt(project: Project, file: VirtualFile, document: Document, offset: Int): List<CelviLocation> {
	val server = CelviServer.get(project)
	val position = server.position(document, offset)
	val result = server.await(server.request {
		it.textDocumentService.definition(DefinitionParams(TextDocumentIdentifier(CelviServer.uriOf(file)), position))
	}, 2000) ?: return emptyList()
	
	val starts = if (result.isLeft) result.left.map { it.uri to it.range.start } else
		result.right.map { it.targetUri to it.targetSelectionRange.start }
	
	return runReadActionBlocking { starts.mapNotNull { (uri, start) -> locate(uri, start) } }
}

internal fun definitionAt(project: Project, file: VirtualFile, document: Document, offset: Int) =
	definitionsAt(project, file, document, offset).firstOrNull()

class CelviHoverAnnotator : Annotator {
	override fun annotate(element: PsiElement, holder: AnnotationHolder) {
		if (isHoverable(element))
			holder.newSilentAnnotation(HighlightInfoType.SYMBOL_TYPE_SEVERITY).create()
	}
}

class CelviTargetElementEvaluator : TargetElementEvaluatorEx2(), TargetElementEvaluatorEx {
	override fun isIdentifierPart(file: PsiFile, text: CharSequence, offset: Int) =
		file.findElementAt(offset)?.let(::isHoverable) == true
}

class CelviDocumentationTargetProvider : DocumentationTargetProvider {
	override fun documentationTargets(file: PsiFile, offset: Int): List<DocumentationTarget> {
		if (file.language == CelpLanguage)
			return listOfNotNull(projectStringAt(file, offset)?.let {
				CelviDocumentationTarget(it, offset - it.textRange.startOffset)
			})
		
		if (file.language != CelviLanguage)
			return emptyList()
		
		val named = hoveredElementAt(file, offset) ?: namedElementAt(file, offset)
		return listOfNotNull(named?.let(::CelviDocumentationTarget)
			?: documentedNameAt(file, offset)?.let { CelviDocumentationTarget(it, offset - it.textRange.startOffset) })
	}
}

class CelviDocumentationTarget(private val element: PsiElement, private val inside: Int = 0) : DocumentationTarget {
	val project get() = element.project
	
	override fun createPointer(): Pointer<out DocumentationTarget> {
		val pointer = SmartPointerManager.createPointer(element)
		return Pointer { pointer.element?.let { CelviDocumentationTarget(it, inside) } }
	}
	
	override fun computePresentation() = TargetPresentation.builder(element.text).presentation()
	
	override fun computeDocumentationHint() = describe()
	
	override fun computeDocumentation() = describe()?.let { DocumentationResult.documentation(it) }
	
	private fun describe(): String? {
		val (project, uri, position) = runReadActionBlocking<Triple<Project, String, Position>?> {
			val file = element.containingFile ?: return@runReadActionBlocking null
			val virtualFile = file.virtualFile ?: return@runReadActionBlocking null
			val document = file.viewProvider.document ?: return@runReadActionBlocking null
			Triple(file.project, CelviServer.uriOf(virtualFile),
				CelviServer.get(file.project).position(document, element.textRange.startOffset + inside))
		} ?: return null
		
		val server = CelviServer.get(project)
		val description = server.await(server.request("celvi/describe") {
			it.describe(TextDocumentPositionParams(TextDocumentIdentifier(uri), position))
		}) ?: return null
		
		val names = semanticColors(description, server.legend)
		return describeInHtml(project, highlightSignature(description.text, names), description.documentation)
	}
	
	private fun semanticColors(description: CelviDescription, legend: SemanticTokensLegend?): Map<Int, TextAttributesKey> {
		val colors = mutableMapOf<Int, TextAttributesKey>()
		val tokens = description.tokens
		for (index in 0 until tokens.size - 3 step 4) {
			val start = tokens[index]
			val type = legend?.tokenTypes?.getOrNull(tokens[index + 2]) ?: continue
			val modifiers = legend.tokenModifiers.filterIndexed { bit, _ -> tokens[index + 3] and (1 shl bit) != 0 }.toSet()
			val text = description.text.substring(start, (start + tokens[index + 1]).coerceAtMost(description.text.length))
			CelviSemanticHighlighter.colorOf(type, modifiers, text)?.let { colors[start] = it }
		}
		
		return colors
	}
}

internal fun highlightSignature(code: String, names: Map<Int, TextAttributesKey>): String {
	val scanner = CelviScanner()
	scanner.start(code, 0, code.length, CelviScanner.NORMAL)
	val tokens = mutableListOf<Pair<CelviToken, String>>()
	val starts = mutableListOf<Int>()
	while (true) {
		val type = scanner.tokenType ?: break
		tokens += type to code.substring(scanner.tokenStart, scanner.tokenEnd)
		starts += scanner.tokenStart
		scanner.advance()
	}
	
	val html = StringBuilder()
	for ((index, token) in tokens.withIndex()) {
		val (type, text) = token
		val key = names[starts[index]] ?: if (type == CelviToken.IDENTIFIER && namesKind(tokens, index))
			CelviScanner.keywordCategory(text)?.let(CelviHighlighter::colorOf)
		else
			CelviHighlighter.colorOf(type)
		
		val escaped = StringUtil.escapeXmlEntities(text)
		if (key == null)
			html.append(escaped)
		else
			HtmlSyntaxInfoUtil.appendStyledSpan(html, key, escaped, 1f)
	}
	
	return html.toString()
}

private fun namesKind(tokens: List<Pair<CelviToken, String>>, index: Int): Boolean {
	val previous = tokens.subList(0, index).lastOrNull { it.first != CelviToken.WHITESPACE }?.first
	val next = tokens.subList(index + 1, tokens.size).firstOrNull { it.first != CelviToken.WHITESPACE }?.first
	return previous != CelviToken.DOT && next != CelviToken.COLON
}

class CelviGotoDeclarationHandler : GotoDeclarationHandler {
	override fun getGotoDeclarationTargets(source: PsiElement?, offset: Int, editor: Editor): Array<PsiElement>? {
		val start = when {
			source == null -> return null
			isNamed(source) -> source.textRange.startOffset
			isProjectString(source) || isDocumentedName(source, offset - source.textRange.startOffset) -> offset
			else -> return null
		}
		
		val project = editor.project ?: return null
		val file = source.containingFile?.virtualFile ?: return null
		val locations = definitionsAt(project, file, editor.document, start)
		if (locations.isEmpty() || locations.first().isAt(source))
			return null
		
		return locations.mapNotNull {
			PsiManager.getInstance(project).findFile(it.file)?.findElementAt(it.offset)
		}.toTypedArray().takeIf { it.isNotEmpty() }
	}
}
