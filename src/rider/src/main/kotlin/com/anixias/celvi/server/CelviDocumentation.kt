package com.anixias.celvi.server

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.codeInsight.editorActions.enter.EnterHandlerDelegate.Result
import com.intellij.codeInsight.editorActions.enter.EnterHandlerDelegateAdapter
import com.intellij.codeInsight.lookup.LookupElement
import com.intellij.lang.documentation.DocumentationMarkup
import com.intellij.markdown.utils.doc.DocMarkdownToHtmlConverter
import com.intellij.model.Pointer
import com.intellij.openapi.actionSystem.DataContext
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.editor.ScrollType
import com.intellij.openapi.editor.actionSystem.EditorActionHandler
import com.intellij.openapi.fileEditor.OpenFileDescriptor
import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.popup.JBPopup
import com.intellij.openapi.ui.popup.JBPopupFactory
import com.intellij.openapi.util.Ref
import com.intellij.openapi.wm.WindowManager
import com.intellij.platform.backend.documentation.DocumentationLinkHandler
import com.intellij.platform.backend.documentation.DocumentationResult
import com.intellij.platform.backend.documentation.DocumentationTarget
import com.intellij.platform.backend.documentation.LinkResolveResult
import com.intellij.platform.backend.documentation.LookupElementDocumentationTargetProvider
import com.intellij.platform.backend.presentation.TargetPresentation
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import org.eclipse.lsp4j.CompletionItem
import org.eclipse.lsp4j.Position

private const val LINK_SCHEME = "celvi:"

private val documentedName = Regex("""(?:^///[ \t]*@use[ \t]+|@)\[(?:[^\[\]]|\[])*]|^///[ \t]*@\w+""")

private val documentationStart = Regex("""^[ \t]*///(?!/)""")

private val declarationLink = Regex("""$LINK_SCHEME(.+)#L(\d+),(\d+)""")

internal fun isDocumentedName(element: PsiElement, inside: Int) =
	CelviTokenTypes.tokenOf(element.node?.elementType) == CelviToken.LINE_COMMENT &&
		documentationStart.containsMatchIn(element.text) &&
		documentedName.findAll(element.text).any { inside in it.range.first..it.range.last + 1 }

internal fun documentedNameAt(file: PsiFile, offset: Int): PsiElement? = sequenceOf(offset, offset - 1)
	.mapNotNull(file::findElementAt)
	.firstOrNull { isDocumentedName(it, offset - it.textRange.startOffset) }

internal fun isInDocumentation(editor: Editor, offset: Int): Boolean {
	val lineStart = editor.document.getLineStartOffset(editor.document.getLineNumber(offset))
	return documentationStart.containsMatchIn(editor.document.charsSequence.subSequence(lineStart, offset))
}

internal fun toHtml(project: Project, markdown: String) =
	DocMarkdownToHtmlConverter.convert(project, markdown.replace("](file:", "]($LINK_SCHEME"))

internal fun describeInHtml(project: Project, signature: String, documentation: String) =
	DocumentationMarkup.DEFINITION_START + signature + DocumentationMarkup.DEFINITION_END +
		if (documentation.isEmpty()) "" else
			DocumentationMarkup.CONTENT_START + toHtml(project, documentation) + DocumentationMarkup.CONTENT_END

class CelviLinkHandler : DocumentationLinkHandler {
	override fun resolveLink(target: DocumentationTarget, url: String): LinkResolveResult? {
		val project = (target as? CelviDocumentationTarget)?.project ?: return null
		val (path, line, character) = declarationLink.matchEntire(url)?.destructured ?: return null
		val location = locate("file:$path", Position(line.toInt() - 1, character.toInt() - 1)) ?: return null
		ApplicationManager.getApplication().invokeLater({
			WindowManager.getInstance().getFrame(project)?.let {
				JBPopupFactory.getInstance().getChildPopups(it).forEach(JBPopup::cancel)
			}
			
			OpenFileDescriptor(project, location.file, location.offset).navigate(true)
		}, project.disposed)
		return LinkResolveResult.resolvedTarget(target)
	}
}

class CelviItemDocumentationProvider : LookupElementDocumentationTargetProvider {
	override fun documentationTarget(file: PsiFile, element: LookupElement, offset: Int): DocumentationTarget? =
		(element.`object` as? CompletionItem)?.takeIf { it.detail != null }
			?.let { CelviItemDocumentationTarget(file.project, it) }
}

private class CelviItemDocumentationTarget(private val project: Project, private val item: CompletionItem) :
	DocumentationTarget {
	override fun createPointer() = Pointer.hardPointer(this)
	
	override fun computePresentation() = TargetPresentation.builder(item.label).presentation()
	
	override fun computeDocumentation() = DocumentationResult.documentation(describeInHtml(project,
		highlightSignature(item.detail, emptyMap()), item.documentation?.right?.value.orEmpty()))
}

class CelviDocumentationEnterHandler : EnterHandlerDelegateAdapter() {
	override fun preprocessEnter(file: PsiFile, editor: Editor, caretOffset: Ref<Int>, caretAdvance: Ref<Int>,
		dataContext: DataContext, originalHandler: EditorActionHandler?): Result {
		if (file.language != CelviLanguage)
			return Result.Continue
		
		val document = editor.document
		val offset = caretOffset.get()
		val lineStart = document.getLineStartOffset(document.getLineNumber(offset))
		val start = documentationStart.find(document.charsSequence.subSequence(lineStart, offset))
			?: return Result.Continue
		
		val continued = "\n${start.value} "
		document.insertString(offset, continued)
		editor.caretModel.moveToOffset(offset + continued.length)
		editor.scrollingModel.scrollToCaret(ScrollType.RELATIVE)
		return Result.Stop
	}
}
