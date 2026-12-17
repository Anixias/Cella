package com.anixias.celvi.editor

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.lexer.CelpToken
import com.anixias.celvi.lexer.CelpTokenTypes
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.application.options.CodeStyle
import com.intellij.codeInsight.editorActions.SimpleTokenSetQuoteHandler
import com.intellij.codeInsight.editorActions.TypedHandlerDelegate
import com.intellij.lang.BracePair
import com.intellij.lang.Commenter
import com.intellij.lang.Language
import com.intellij.lang.PairedBraceMatcher
import com.intellij.openapi.editor.Document
import com.intellij.openapi.editor.Editor
import com.intellij.openapi.project.Project
import com.intellij.psi.PsiElement
import com.intellij.psi.PsiFile
import com.intellij.psi.codeStyle.lineIndent.LineIndentProvider
import com.intellij.psi.tree.IElementType
import com.intellij.spellchecker.BundledDictionaryProvider
import com.intellij.spellchecker.tokenizer.SpellcheckingStrategy
import com.intellij.spellchecker.tokenizer.Tokenizer

class CelviCommenter : Commenter {
	override fun getLineCommentPrefix() = "//"
	override fun getBlockCommentPrefix() = "/*"
	override fun getBlockCommentSuffix() = "*/"
	override fun getCommentedBlockCommentPrefix(): String? = null
	override fun getCommentedBlockCommentSuffix(): String? = null
}

class CelpCommenter : Commenter {
	override fun getLineCommentPrefix() = "#"
	override fun getBlockCommentPrefix(): String? = null
	override fun getBlockCommentSuffix(): String? = null
	override fun getCommentedBlockCommentPrefix(): String? = null
	override fun getCommentedBlockCommentSuffix(): String? = null
}

private val celviOperands = setOf(
	CelviToken.IDENTIFIER, CelviToken.DECLARATION_KEYWORD, CelviToken.CONTROL_KEYWORD, CelviToken.MODIFIER_KEYWORD,
	CelviToken.VALUE_KEYWORD, CelviToken.OPERATOR_KEYWORD, CelviToken.BUILTIN_TYPE, CelviToken.INTEGER, CelviToken.FLOAT,
	CelviToken.STRING, CelviToken.CHAR
)

private val celpOperands = setOf(CelpToken.KEY, CelpToken.NUMBER, CelpToken.BOOLEAN, CelpToken.STRING)

class CelviBraceMatcher : PairedBraceMatcher {
	private val pairs = arrayOf(
		BracePair(CelviTokenTypes[CelviToken.LEFT_BRACE], CelviTokenTypes[CelviToken.RIGHT_BRACE], true),
		BracePair(CelviTokenTypes[CelviToken.LEFT_PAREN], CelviTokenTypes[CelviToken.RIGHT_PAREN], false),
		BracePair(CelviTokenTypes[CelviToken.LEFT_BRACKET], CelviTokenTypes[CelviToken.RIGHT_BRACKET], false),
		BracePair(CelviTokenTypes[CelviToken.INTERPOLATION_START], CelviTokenTypes[CelviToken.INTERPOLATION_END], false)
	)
	
	override fun getPairs() = pairs
	override fun isPairedBracesAllowedBeforeType(lbraceType: IElementType, contextType: IElementType?) =
		CelviTokenTypes.tokenOf(contextType) !in celviOperands
	override fun getCodeConstructStart(file: PsiFile?, openingBraceOffset: Int) = openingBraceOffset
}

class CelpBraceMatcher : PairedBraceMatcher {
	private val pairs = arrayOf(
		BracePair(CelpTokenTypes[CelpToken.LEFT_BRACKET], CelpTokenTypes[CelpToken.RIGHT_BRACKET], false),
		BracePair(CelpTokenTypes[CelpToken.LEFT_BRACE], CelpTokenTypes[CelpToken.RIGHT_BRACE], false)
	)
	
	override fun getPairs() = pairs
	override fun isPairedBracesAllowedBeforeType(lbraceType: IElementType, contextType: IElementType?) =
		CelpTokenTypes.tokenOf(contextType) !in celpOperands
	override fun getCodeConstructStart(file: PsiFile?, openingBraceOffset: Int) = openingBraceOffset
}

class CelviQuoteHandler : SimpleTokenSetQuoteHandler(CelviTokenTypes.STRINGS)

class CelpQuoteHandler : SimpleTokenSetQuoteHandler(CelpTokenTypes.STRINGS)

class CelviSpellcheckingStrategy : SpellcheckingStrategy() {
	private val checked = setOf(CelviToken.LINE_COMMENT, CelviToken.DOC_COMMENT, CelviToken.BLOCK_COMMENT,
		CelviToken.STRING)
	
	override fun getTokenizer(element: PsiElement): Tokenizer<*> =
		if (CelviTokenTypes.tokenOf(element.node?.elementType) in checked) TEXT_TOKENIZER else EMPTY_TOKENIZER
}

class CelpSpellcheckingStrategy : SpellcheckingStrategy() {
	override fun getTokenizer(element: PsiElement): Tokenizer<*> =
		if (CelpTokenTypes.tokenOf(element.node?.elementType) == CelpToken.COMMENT) TEXT_TOKENIZER else EMPTY_TOKENIZER
}

private fun indentUnit(project: Project, document: Document): String {
	val options = CodeStyle.getIndentOptions(project, document)
	return if (options.USE_TAB_CHARACTER) "\t" else " ".repeat(options.INDENT_SIZE)
}

class CelviLineIndentProvider : LineIndentProvider {
	override fun getLineIndent(project: Project, editor: Editor, language: Language?, offset: Int) =
		CelviIndenter.indentAt(editor.document.immutableCharSequence, offset, indentUnit(project, editor.document))
	
	override fun isSuitableFor(language: Language?) = language?.isKindOf(CelviLanguage) == true
}

class CelviBraceIndentHandler : TypedHandlerDelegate() {
	override fun charTyped(c: Char, project: Project, editor: Editor, file: PsiFile): Result {
		if (file.language != CelviLanguage || c != '{' && c != '}')
			return Result.CONTINUE
		
		val document = editor.document
		val text = document.immutableCharSequence
		val line = document.getLineNumber(editor.caretModel.offset)
		val lineStart = document.getLineStartOffset(line)
		var contentStart = lineStart
		while (text[contentStart] == ' ' || text[contentStart] == '\t')
			contentStart++
		
		if (text[contentStart] != c || contentStart + 1 != editor.caretModel.offset)
			return Result.CONTINUE
		
		val indent = CelviIndenter.indentAt(text, lineStart, indentUnit(project, document)) ?: return Result.CONTINUE
		if (text.subSequence(lineStart, contentStart).toString() != indent)
			document.replaceString(lineStart, contentStart, indent)
		
		return Result.CONTINUE
	}
}

class CelviDictionaryProvider : BundledDictionaryProvider {
	override fun getBundledDictionaries() = arrayOf("/dictionaries/celvi.dic")
}
