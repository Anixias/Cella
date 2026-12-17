package com.anixias.celvi.server

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.lexer.CelviScanner
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.codeInsight.AutoPopupController
import com.intellij.codeInsight.completion.CompletionContributor
import com.intellij.codeInsight.completion.CompletionParameters
import com.intellij.codeInsight.completion.CompletionResultSet
import com.intellij.codeInsight.completion.InsertHandler
import com.intellij.codeInsight.completion.CompletionSorter
import com.intellij.codeInsight.completion.InsertionContext
import com.intellij.codeInsight.editorActions.TypedHandlerDelegate
import com.intellij.codeInsight.lookup.LookupElement
import com.intellij.codeInsight.lookup.LookupElementBuilder
import com.intellij.codeInsight.lookup.LookupElementWeigher
import com.intellij.codeInsight.template.TemplateManager
import com.intellij.codeInsight.template.impl.ConstantNode
import com.intellij.icons.AllIcons
import com.intellij.lang.parameterInfo.CreateParameterInfoContext
import com.intellij.lang.parameterInfo.ParameterInfoHandler
import com.intellij.lang.parameterInfo.ParameterInfoUIContext
import com.intellij.lang.parameterInfo.UpdateParameterInfoContext
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.text.StringUtil
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import org.eclipse.lsp4j.CompletionItem
import org.eclipse.lsp4j.CompletionItemKind
import org.eclipse.lsp4j.CompletionList
import org.eclipse.lsp4j.CompletionParams
import org.eclipse.lsp4j.InsertTextFormat
import org.eclipse.lsp4j.Position
import org.eclipse.lsp4j.SignatureHelpParams
import org.eclipse.lsp4j.SignatureInformation
import org.eclipse.lsp4j.TextDocumentIdentifier
import org.eclipse.lsp4j.TextEdit
import javax.swing.Icon

class CelviCompletionContributor : CompletionContributor() {
	override fun fillCompletionVariants(parameters: CompletionParameters, result: CompletionResultSet) {
		val editor = parameters.editor
		val project = editor.project ?: return
		val file = parameters.originalFile.virtualFile ?: return
		val server = CelviServer.get(project)
		val position = server.position(editor.document, parameters.offset)
		val future = server.request {
			it.textDocumentService.completion(CompletionParams(TextDocumentIdentifier(CelviServer.uriOf(file)), position))
		}
		
		val list = server.await(future, 3000) ?: return
		val items = if (list.isLeft) list.left else list.right.items
		val named = result.withPrefixMatcher(namePrefix(editor.document.charsSequence, parameters.offset))
		val sorted = named.withRelevanceSorter(CompletionSorter.defaultSorter(parameters, named.prefixMatcher)
			.weighBefore("priority", SortTextWeigher))
		
		for (item in items)
			sorted.addElement(toLookup(item))
	}
	
	private fun namePrefix(text: CharSequence, offset: Int): String {
		var start = offset
		while (start > 0 && CelviScanner.isIdentifierContinue(Character.codePointBefore(text, start)))
			start -= Character.charCount(Character.codePointBefore(text, start))
		
		return text.substring(start, offset)
	}
	
	private fun toLookup(item: CompletionItem): LookupElement {
		var builder = LookupElementBuilder.create(item, item.label)
			.withIcon(iconOf(item.kind))
			.withTailText(item.labelDetails?.detail, true)
			.withTypeText(item.labelDetails?.description, true)
			.withBoldness(item.kind == CompletionItemKind.Keyword)
		
		val text = item.insertText ?: item.label
		val snippet = if (item.insertTextFormat == InsertTextFormat.Snippet) SnippetInsertHandler(text) else null
		val edits = item.additionalTextEdits.orEmpty()
		if (edits.isNotEmpty())
			builder = builder.withInsertHandler(ImportInsertHandler(edits, snippet))
		else if (snippet != null)
			builder = builder.withInsertHandler(snippet)
		
		return builder
	}
	
	private object SortTextWeigher : LookupElementWeigher("celviSortText") {
		override fun weigh(element: LookupElement): Comparable<*> =
			(element.`object` as? CompletionItem)?.sortText ?: element.lookupString
	}
	
	private fun iconOf(kind: CompletionItemKind?): Icon? = when (kind) {
		CompletionItemKind.Method -> AllIcons.Nodes.Method
		CompletionItemKind.Function -> AllIcons.Nodes.Function
		CompletionItemKind.Field -> AllIcons.Nodes.Field
		CompletionItemKind.Variable -> AllIcons.Nodes.Variable
		CompletionItemKind.Class, CompletionItemKind.Struct -> AllIcons.Nodes.Class
		CompletionItemKind.Interface -> AllIcons.Nodes.Interface
		CompletionItemKind.Module -> AllIcons.Nodes.Package
		CompletionItemKind.Property -> AllIcons.Nodes.Property
		CompletionItemKind.Enum -> AllIcons.Nodes.Enum
		CompletionItemKind.EnumMember -> AllIcons.Nodes.Field
		CompletionItemKind.Constant -> AllIcons.Nodes.Constant
		CompletionItemKind.TypeParameter -> AllIcons.Nodes.Type
		else -> null
	}
}

class ImportInsertHandler(private val edits: List<TextEdit>, private val next: InsertHandler<LookupElement>?) :
	InsertHandler<LookupElement> {
	override fun handleInsert(context: InsertionContext, item: LookupElement) {
		val document = context.document
		val ranges = edits.map { offsetOf(document, it.range.start) to offsetOf(document, it.range.end) }
		for ((edit, range) in edits.zip(ranges).sortedByDescending { it.second.first })
			document.replaceString(range.first, range.second, edit.newText)
		
		next?.handleInsert(context, item)
	}
	
	private fun offsetOf(document: Document, position: Position): Int {
		if (position.line >= document.lineCount)
			return document.textLength
		
		val lineStart = document.getLineStartOffset(position.line)
		return (lineStart + position.character).coerceAtMost(document.getLineEndOffset(position.line))
	}
}

class SnippetInsertHandler(private val snippet: String) : InsertHandler<LookupElement> {
	private val placeholder = Regex("""\$\{(\d+)}|\$0""")
	
	override fun handleInsert(context: InsertionContext, item: LookupElement) {
		val editor = context.editor
		val isCall = '(' in snippet
		if (isCall && context.completionChar == '(')
			context.setAddCompletionChar(false)
		
		context.document.deleteString(context.startOffset, context.tailOffset)
		editor.caretModel.moveToOffset(context.startOffset)
		
		val manager = TemplateManager.getInstance(context.project)
		val template = manager.createTemplate("", "")
		template.isToReformat = false
		var position = 0
		for (match in placeholder.findAll(snippet)) {
			template.addTextSegment(snippet.substring(position, match.range.first))
			val number = match.groupValues[1]
			if (number.isEmpty())
				template.addEndVariable()
			else
				template.addVariable("P$number", ConstantNode(""), ConstantNode(""), true)
			
			position = match.range.last + 1
		}
		
		template.addTextSegment(snippet.substring(position))
		manager.startTemplate(editor, template)
		if (isCall)
			AutoPopupController.getInstance(context.project).autoPopupParameterInfo(editor, null)
	}
}

class CelviParameterInfoHandler : ParameterInfoHandler<PsiElement, SignatureInformation> {
	override fun findElementForParameterInfo(context: CreateParameterInfoContext): PsiElement? {
		val project = context.project
		val file = context.file.virtualFile ?: return null
		val server = CelviServer.get(project)
		val position = server.position(context.editor.document, context.offset)
		val help = server.await(server.request {
			it.textDocumentService.signatureHelp(SignatureHelpParams(TextDocumentIdentifier(CelviServer.uriOf(file)), position))
		}, 2000) ?: return null
		
		if (help.signatures.isNullOrEmpty())
			return null
		
		context.itemsToShow = help.signatures.toTypedArray()
		return findCallStart(context.file, context.editor, context.offset)
	}
	
	override fun showParameterInfo(element: PsiElement, context: CreateParameterInfoContext) =
		context.showHint(element, element.textRange.startOffset, this)
	
	override fun findElementForUpdatingParameterInfo(context: UpdateParameterInfoContext): PsiElement? =
		findCallStart(context.file, context.editor, context.offset)
	
	override fun updateParameterInfo(element: PsiElement, context: UpdateParameterInfoContext) {
		if (element.textRange.startOffset != context.parameterOwner?.textRange?.startOffset) {
			context.removeHint()
			return
		}
		
		context.setCurrentParameter(argumentIndex(context.editor.document.charsSequence, element.textRange.startOffset,
			context.offset))
	}
	
	override fun updateUI(signature: SignatureInformation, context: ParameterInfoUIContext) {
		val label = signature.label
		val active = signature.parameters?.getOrNull(context.currentParameterIndex)
		val parameter = active?.label
		val range = when {
			parameter == null -> -1 to -1
			parameter.isRight -> parameter.right.first to parameter.right.second
			else -> label.indexOf(parameter.left).let { it to it + parameter.left.length }
		}
		
		val description = active?.documentation?.right?.value
		val project = context.parameterOwner?.project
		if (description == null || project == null) {
			context.setupUIComponentPresentation(label, range.first, range.second, false, false, false,
				context.defaultParameterColor)
			return
		}
		
		val (before, rest) = label.substring(0, range.first) to label.substring(range.second)
		context.setupRawUIComponentPresentation("<html>" + StringUtil.escapeXmlEntities(before) + "<b>" +
			StringUtil.escapeXmlEntities(label.substring(range.first, range.second)) + "</b>" +
			StringUtil.escapeXmlEntities(rest) + toHtml(project, description) + "</html>")
	}
	
	private fun findCallStart(file: PsiFile, editor: Editor, offset: Int): PsiElement? {
		val open = findOpenParenthesis(editor.document.charsSequence, offset) ?: return null
		return file.findElementAt(open)
	}
	
	private fun tokensBefore(text: CharSequence, offset: Int): List<Pair<CelviToken, Int>> {
		val scanner = CelviScanner()
		scanner.start(text, 0, minOf(offset, text.length), CelviScanner.NORMAL)
		val tokens = mutableListOf<Pair<CelviToken, Int>>()
		while (true) {
			val type = scanner.tokenType ?: break
			tokens.add(type to scanner.tokenStart)
			scanner.advance()
		}
		
		return tokens
	}
	
	private fun findOpenParenthesis(text: CharSequence, offset: Int): Int? {
		var depth = 0
		for ((type, start) in tokensBefore(text, offset).asReversed()) {
			when (type) {
				CelviToken.RIGHT_PAREN, CelviToken.RIGHT_BRACKET, CelviToken.RIGHT_BRACE -> depth++
				CelviToken.LEFT_PAREN -> if (depth == 0) return start else depth--
				CelviToken.LEFT_BRACKET, CelviToken.LEFT_BRACE -> if (depth == 0) return null else depth--
				else -> {}
			}
		}
		
		return null
	}
	
	private fun argumentIndex(text: CharSequence, open: Int, offset: Int): Int {
		var depth = 0
		var index = 0
		for ((type, start) in tokensBefore(text, offset)) {
			if (start <= open)
				continue
			
			when (type) {
				CelviToken.LEFT_PAREN, CelviToken.LEFT_BRACKET, CelviToken.LEFT_BRACE -> depth++
				CelviToken.RIGHT_PAREN, CelviToken.RIGHT_BRACKET, CelviToken.RIGHT_BRACE -> depth--
				CelviToken.COMMA -> if (depth == 0) index++
				else -> {}
			}
		}
		
		return index
	}
}

private val completionKeywords =
	setOf("ret", "if", "while", "match", "in", "is", "panic", "drop", "own", "break", "cont", "impl",
		"req")

private const val OperatorCharacters = ".=+-*/%&|^<>!"

private val stringParts = setOf(CelviToken.STRING, CelviToken.STRING_ESCAPE, CelviToken.INVALID_STRING_ESCAPE,
	CelviToken.INTERPOLATION_END)

private val spacedOperators = setOf(
	"=", "+", "-", "*", "/", "%", "&", "|", "^", "<<", ">>", "<", ">", "<=", ">=", "==", "!=", "&&", "||", "+=", "-=",
	"*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "+%", "-%", "*%", "..", "..=", "=>", "->"
)

class CelviTypedHandler : TypedHandlerDelegate() {
	override fun checkAutoPopup(charTyped: Char, project: Project, editor: Editor, file: PsiFile): Result {
		if (file.language != CelviLanguage)
			return Result.CONTINUE
		
		when (charTyped) {
			'.' -> AutoPopupController.getInstance(project).scheduleAutoPopup(editor)
			'@', '[', '$' -> if (isInDocumentation(editor, editor.caretModel.offset))
				AutoPopupController.getInstance(project).scheduleAutoPopup(editor)
			' ' -> if (followsCompletionKeyword(editor, file) || followsOperator(editor, file))
				AutoPopupController.getInstance(project).scheduleAutoPopup(editor)
			'{' -> if (opensInterpolation(editor, file))
				AutoPopupController.getInstance(project).scheduleAutoPopup(editor)
			'(', ',' -> AutoPopupController.getInstance(project).autoPopupParameterInfo(editor, null)
		}
		
		return Result.CONTINUE
	}
	
	private fun opensInterpolation(editor: Editor, file: PsiFile): Boolean {
		val offset = editor.caretModel.offset
		val text = editor.document.charsSequence
		var backslashes = 0
		while (offset - backslashes > 0 && text[offset - backslashes - 1] == '\\')
			backslashes++
		
		if (offset == 0 || backslashes % 2 == 1)
			return false
		
		val element = file.findElementAt(offset - 1) ?: return false
		val type = CelviTokenTypes.tokenOf(element.node.elementType)
		val closesString = type == CelviToken.STRING && element.textLength > 1 && element.text.endsWith('"') &&
			element.textRange.endOffset == offset
		
		return type in stringParts && !closesString
	}
	
	private fun followsOperator(editor: Editor, file: PsiFile): Boolean {
		val offset = editor.caretModel.offset
		val text = editor.document.charsSequence
		var start = offset
		while (start > 0 && text[start - 1] in OperatorCharacters)
			start--
		
		if (text.subSequence(start, offset).toString() !in spacedOperators)
			return false
		
		val type = file.findElementAt(offset - 1)?.node?.elementType ?: return true
		return type !in CelviTokenTypes.COMMENTS && type !in CelviTokenTypes.STRINGS
	}
	
	private fun followsCompletionKeyword(editor: Editor, file: PsiFile): Boolean {
		val offset = editor.caretModel.offset
		val text = editor.document.charsSequence
		var start = offset
		while (start > 0 && (text[start - 1].isLetterOrDigit() || text[start - 1] == '_'))
			start--
		
		val word = text.subSequence(start, offset).toString()
		if (word !in completionKeywords)
			return false
		
		val element = file.findElementAt(offset - 1) ?: return true
		return element.text == word
	}
}
