package com.anixias.celvi.lexer

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.CelpLanguage
import com.intellij.psi.TokenType
import com.intellij.psi.tree.IElementType
import com.intellij.psi.tree.IFileElementType
import com.intellij.psi.tree.TokenSet

object CelviTokenTypes {
	private val types = CelviToken.entries.associateWith {
		when (it) {
			CelviToken.WHITESPACE -> TokenType.WHITE_SPACE
			CelviToken.BAD_CHARACTER -> TokenType.BAD_CHARACTER
			else -> IElementType(it.name, CelviLanguage)
		}
	}
	
	private val tokens = types.entries.associate { (token, type) -> type to token }
	
	val FILE = IFileElementType(CelviLanguage)
	
	operator fun get(token: CelviToken): IElementType = types.getValue(token)
	
	fun tokenOf(type: IElementType?): CelviToken? = tokens[type]
	
	val COMMENTS = TokenSet.create(this[CelviToken.LINE_COMMENT], this[CelviToken.DOC_COMMENT],
		this[CelviToken.BLOCK_COMMENT])
	val STRINGS = TokenSet.create(this[CelviToken.STRING], this[CelviToken.CHAR])
}

object CelpTokenTypes {
	private val types = CelpToken.entries.associateWith {
		when (it) {
			CelpToken.WHITESPACE -> TokenType.WHITE_SPACE
			CelpToken.BAD_CHARACTER -> TokenType.BAD_CHARACTER
			else -> IElementType("CELP_${it.name}", CelpLanguage)
		}
	}
	
	private val tokens = types.entries.associate { (token, type) -> type to token }
	
	val FILE = IFileElementType(CelpLanguage)
	
	operator fun get(token: CelpToken): IElementType = types.getValue(token)
	
	fun tokenOf(type: IElementType?): CelpToken? = tokens[type]
	
	val COMMENTS = TokenSet.create(this[CelpToken.COMMENT])
	val STRINGS = TokenSet.create(this[CelpToken.STRING])
}
