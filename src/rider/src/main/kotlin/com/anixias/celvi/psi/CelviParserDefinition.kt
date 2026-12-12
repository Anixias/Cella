package com.anixias.celvi.psi

import com.anixias.celvi.CelviFileType
import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.CelpFileType
import com.anixias.celvi.CelpLanguage
import com.anixias.celvi.lexer.CelpLexer
import com.anixias.celvi.lexer.CelpTokenTypes
import com.anixias.celvi.lexer.CelviLexer
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.extapi.psi.ASTWrapperPsiElement
import com.intellij.extapi.psi.PsiFileBase
import com.intellij.lang.ASTNode
import com.intellij.lang.ParserDefinition
import com.intellij.lang.PsiParser
import com.intellij.openapi.project.Project
import com.intellij.psi.FileViewProvider
import com.intellij.psi.PsiElement

class CelviFile(viewProvider: FileViewProvider) : PsiFileBase(viewProvider, CelviLanguage) {
	override fun getFileType() = CelviFileType
}

class CelpFile(viewProvider: FileViewProvider) : PsiFileBase(viewProvider, CelpLanguage) {
	override fun getFileType() = CelpFileType
}

private val flatParser = PsiParser { root, builder ->
	val file = builder.mark()
	while (!builder.eof())
		builder.advanceLexer()
	
	file.done(root)
	builder.treeBuilt
}

private val structureParser = PsiParser { root, builder ->
	val file = builder.mark()
	parseStructure(builder)
	file.done(root)
	builder.treeBuilt
}

class CelviParserDefinition : ParserDefinition {
	override fun createLexer(project: Project?) = CelviLexer()
	override fun createParser(project: Project?) = structureParser
	override fun getFileNodeType() = CelviTokenTypes.FILE
	override fun getCommentTokens() = CelviTokenTypes.COMMENTS
	override fun getStringLiteralElements() = CelviTokenTypes.STRINGS
	override fun createElement(node: ASTNode): PsiElement = ASTWrapperPsiElement(node)
	override fun createFile(viewProvider: FileViewProvider) = CelviFile(viewProvider)
}

class CelpParserDefinition : ParserDefinition {
	override fun createLexer(project: Project?) = CelpLexer()
	override fun createParser(project: Project?) = flatParser
	override fun getFileNodeType() = CelpTokenTypes.FILE
	override fun getCommentTokens() = CelpTokenTypes.COMMENTS
	override fun getStringLiteralElements() = CelpTokenTypes.STRINGS
	override fun createElement(node: ASTNode): PsiElement = ASTWrapperPsiElement(node)
	override fun createFile(viewProvider: FileViewProvider) = CelpFile(viewProvider)
}
