package com.anixias.celvi.highlighting

import com.anixias.celvi.lexer.CelpLexer
import com.anixias.celvi.lexer.CelpToken
import com.anixias.celvi.lexer.CelpTokenTypes
import com.anixias.celvi.lexer.CelviLexer
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.openapi.editor.colors.TextAttributesKey
import com.intellij.openapi.fileTypes.SyntaxHighlighter
import com.intellij.openapi.fileTypes.SyntaxHighlighterBase
import com.intellij.openapi.fileTypes.SyntaxHighlighterFactory
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.psi.tree.IElementType

class CelviHighlighter : SyntaxHighlighterBase() {
	override fun getHighlightingLexer() = CelviLexer()
	
	override fun getTokenHighlights(tokenType: IElementType?): Array<TextAttributesKey> =
		pack(CelviTokenTypes.tokenOf(tokenType)?.let(::colorOf))
	
	companion object {
		fun colorOf(token: CelviToken): TextAttributesKey? = when (token) {
			CelviToken.DECLARATION_KEYWORD -> CelviColors.DECLARATION_KEYWORD
			CelviToken.CONTROL_KEYWORD -> CelviColors.CONTROL_KEYWORD
			CelviToken.MODIFIER_KEYWORD -> CelviColors.MODIFIER_KEYWORD
			CelviToken.VALUE_KEYWORD -> CelviColors.VALUE_KEYWORD
			CelviToken.OPERATOR_KEYWORD -> CelviColors.OPERATOR_KEYWORD
			CelviToken.BUILTIN_TYPE -> CelviColors.BUILTIN_TYPE
			CelviToken.LITERAL_SUFFIX -> CelviColors.LITERAL_SUFFIX
			CelviToken.INTEGER, CelviToken.FLOAT -> CelviColors.NUMBER
			CelviToken.STRING -> CelviColors.STRING
			CelviToken.CHAR -> CelviColors.CHAR
			CelviToken.STRING_ESCAPE -> CelviColors.STRING_ESCAPE
			CelviToken.INVALID_STRING_ESCAPE -> CelviColors.INVALID_STRING_ESCAPE
			CelviToken.FORMAT_SPEC -> CelviColors.FORMAT_SPEC
			CelviToken.INTERPOLATION_START, CelviToken.INTERPOLATION_END, CelviToken.FORMAT_SEPARATOR ->
				CelviColors.INTERPOLATION
			CelviToken.LINE_COMMENT -> CelviColors.LINE_COMMENT
			CelviToken.DOC_COMMENT -> CelviColors.DOC_COMMENT
			CelviToken.BLOCK_COMMENT -> CelviColors.BLOCK_COMMENT
			CelviToken.IDENTIFIER -> CelviColors.IDENTIFIER
			CelviToken.LEFT_BRACE, CelviToken.RIGHT_BRACE -> CelviColors.BRACES
			CelviToken.LEFT_PAREN, CelviToken.RIGHT_PAREN -> CelviColors.PARENTHESES
			CelviToken.LEFT_BRACKET, CelviToken.RIGHT_BRACKET -> CelviColors.BRACKETS
			CelviToken.COMMA -> CelviColors.COMMA
			CelviToken.DOT -> CelviColors.DOT
			CelviToken.COLON -> CelviColors.COLON
			CelviToken.ARROW -> CelviColors.ARROW
			CelviToken.OPERATOR -> CelviColors.OPERATOR
			CelviToken.BAD_CHARACTER -> CelviColors.BAD_CHARACTER
			CelviToken.WHITESPACE -> null
		}
	}
}

class CelviHighlighterFactory : SyntaxHighlighterFactory() {
	override fun getSyntaxHighlighter(project: Project?, virtualFile: VirtualFile?): SyntaxHighlighter =
		CelviHighlighter()
}

class CelpHighlighter : SyntaxHighlighterBase() {
	override fun getHighlightingLexer() = CelpLexer()
	
	override fun getTokenHighlights(tokenType: IElementType?): Array<TextAttributesKey> =
		pack(CelpTokenTypes.tokenOf(tokenType)?.let(::colorOf))
	
	private fun colorOf(token: CelpToken): TextAttributesKey? = when (token) {
		CelpToken.COMMENT -> CelviColors.PROJECT_COMMENT
CelpToken.KEY -> CelviColors.PROJECT_KEY
		CelpToken.STRING -> CelviColors.STRING
		CelpToken.STRING_ESCAPE -> CelviColors.STRING_ESCAPE
		CelpToken.INVALID_STRING_ESCAPE -> CelviColors.INVALID_STRING_ESCAPE
		CelpToken.NUMBER -> CelviColors.NUMBER
		CelpToken.BOOLEAN -> CelviColors.PROJECT_BOOLEAN
		CelpToken.LEFT_BRACKET, CelpToken.RIGHT_BRACKET -> CelviColors.BRACKETS
		CelpToken.LEFT_BRACE, CelpToken.RIGHT_BRACE -> CelviColors.BRACES
		CelpToken.EQUALS -> CelviColors.PROJECT_EQUALS
		CelpToken.COMMA -> CelviColors.COMMA
		CelpToken.DOT -> CelviColors.DOT
		CelpToken.BAD_CHARACTER -> CelviColors.BAD_CHARACTER
		CelpToken.WHITESPACE -> null
	}
}

class CelpHighlighterFactory : SyntaxHighlighterFactory() {
	override fun getSyntaxHighlighter(project: Project?, virtualFile: VirtualFile?): SyntaxHighlighter =
		CelpHighlighter()
}
