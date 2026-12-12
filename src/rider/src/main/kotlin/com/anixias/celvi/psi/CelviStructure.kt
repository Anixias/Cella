package com.anixias.celvi.psi

import com.anixias.celvi.CelviLanguage
import com.anixias.celvi.lexer.CelviToken
import com.anixias.celvi.lexer.CelviTokenTypes
import com.intellij.lang.ASTNode
import com.intellij.lang.PsiBuilder
import com.intellij.psi.PsiElement
import com.intellij.psi.tree.IElementType
import com.intellij.ui.breadcrumbs.BreadcrumbsProvider

object CelviElementTypes {
	val DECLARATION = IElementType("DECLARATION", CelviLanguage)
}

private val nameTokens = setOf(
	CelviToken.IDENTIFIER, CelviToken.BUILTIN_TYPE, CelviToken.DECLARATION_KEYWORD, CelviToken.CONTROL_KEYWORD,
	CelviToken.MODIFIER_KEYWORD, CelviToken.VALUE_KEYWORD, CelviToken.OPERATOR_KEYWORD, CelviToken.OPERATOR
)

private val visibilities = setOf("pub", "pvt", "mod")

private const val RecordedTokens = 32

private class Statement(val marker: StructureMarker) {
	val tokens = ArrayList<Pair<CelviToken?, String>>()
	var depth = 0
	
	fun record(token: CelviToken?, text: String) {
		if (tokens.size < RecordedTokens)
			tokens += token to text
	}
	
	fun isDeclaration(): Boolean {
		val kinds = tokens.map { it.first }
		if (isExtBlock(tokens.map { it.second }))
			return true
		
		val nameEnd = nameEnd(kinds) ?: return false
		return kinds.getOrNull(nameEnd) == CelviToken.COLON && kinds.getOrNull(nameEnd + 1) != CelviToken.CONTROL_KEYWORD
	}
	
	private fun isExtBlock(texts: List<String>): Boolean {
		var index = 0
		while (index < texts.size && texts[index] in visibilities)
			index++
		
		return index == texts.size - 1 && texts[index] == "ext"
	}
}

private fun skipBrackets(kinds: List<CelviToken?>, start: Int): Int? {
	var depth = 0
	for (index in start until kinds.size) {
		when (kinds[index]) {
			CelviToken.LEFT_BRACKET -> depth++
			CelviToken.RIGHT_BRACKET -> if (--depth == 0) return index + 1
			else -> {}
		}
	}
	
	return null
}

private fun nameEnd(kinds: List<CelviToken?>): Int? {
	val first = kinds.firstOrNull()
	if (first == CelviToken.LEFT_BRACKET)
		return skipBrackets(kinds, 0)
	
	if (first !in nameTokens)
		return null
	
	return if (kinds.getOrNull(1) == CelviToken.LEFT_BRACKET) skipBrackets(kinds, 1) else 1
}

private class Block(val owner: Statement?) {
	var statement: Statement? = null
}

internal interface StructureMarker {
	fun done()
	fun drop()
}

internal interface StructureSource {
	val text: CharSequence
	val token: CelviToken?
	val tokenStart: Int
	val tokenText: String
	fun isAtEnd(): Boolean
	fun mark(): StructureMarker
	fun advance()
}

private class BuilderSource(private val builder: PsiBuilder) : StructureSource {
	override val text: CharSequence get() = builder.originalText
	override val token get() = CelviTokenTypes.tokenOf(builder.tokenType)
	override val tokenStart get() = builder.currentOffset
	override val tokenText get() = builder.tokenText.orEmpty()
	
	override fun isAtEnd() = builder.eof()
	
	override fun mark(): StructureMarker {
		val marker = builder.mark()
		return object : StructureMarker {
			override fun done() = marker.done(CelviElementTypes.DECLARATION)
			override fun drop() = marker.drop()
		}
	}
	
	override fun advance() = builder.advanceLexer()
}

internal fun parseStructure(builder: PsiBuilder) = parseStructure(BuilderSource(builder))

internal fun parseStructure(source: StructureSource) {
	val text = source.text
	val blocks = ArrayDeque<Block>().apply { addLast(Block(null)) }
	var previousEnd = 0
	while (!source.isAtEnd()) {
		val token = source.token
		val start = source.tokenStart
		val tokenText = source.tokenText
		val block = blocks.last()
		var statement = block.statement
		val isOnNewLine = (previousEnd until start).any { text[it] == '\n' }
		if (statement != null && isOnNewLine && statement.depth == 0 && token != CelviToken.LEFT_BRACE) {
			statement.marker.drop()
			statement = null
			block.statement = null
		}
		
		if (token == CelviToken.RIGHT_BRACE && blocks.size > 1) {
			statement?.marker?.drop()
			blocks.removeLast()
			source.advance()
			previousEnd = start + tokenText.length
			block.owner?.let { finish(it) }
			if (block.owner != null)
				blocks.last().statement = null
			
			continue
		}
		
		if (statement == null) {
			statement = Statement(source.mark())
			block.statement = statement
		}
		
		when (token) {
			CelviToken.LEFT_PAREN, CelviToken.LEFT_BRACKET -> statement.depth++
			CelviToken.RIGHT_PAREN, CelviToken.RIGHT_BRACKET -> if (statement.depth > 0) statement.depth--
			else -> {}
		}
		
		if (token == CelviToken.LEFT_BRACE)
			blocks.addLast(Block(statement.takeIf { it.depth == 0 }))
		else
			statement.record(token, tokenText)
		
		source.advance()
		previousEnd = start + tokenText.length
	}
	
	while (blocks.isNotEmpty()) {
		val block = blocks.removeLast()
		block.statement?.marker?.drop()
		val owner = block.owner ?: continue
		finish(owner)
		blocks.lastOrNull()?.takeIf { it.statement === owner }?.statement = null
	}
}

private fun finish(statement: Statement) {
	if (statement.isDeclaration())
		statement.marker.done()
	else
		statement.marker.drop()
}

class CelviBreadcrumbsProvider : BreadcrumbsProvider {
	override fun getLanguages() = arrayOf(CelviLanguage)
	
	override fun acceptElement(element: PsiElement) = element.node?.elementType == CelviElementTypes.DECLARATION
	
	override fun getElementInfo(element: PsiElement): String {
		val tokens = generateSequence(element.node.firstChildNode, ASTNode::getTreeNext)
			.takeWhile { CelviTokenTypes.tokenOf(it.elementType) != CelviToken.LEFT_BRACE }
			.toList()
		
		val header = tokens.joinToString("") { it.text }.lineSequence().first().trim()
		var depth = 0
		for ((index, node) in tokens.withIndex()) {
			when (CelviTokenTypes.tokenOf(node.elementType)) {
				CelviToken.LEFT_BRACKET, CelviToken.LEFT_PAREN -> depth++
				CelviToken.RIGHT_BRACKET, CelviToken.RIGHT_PAREN -> depth--
				CelviToken.COLON -> if (depth == 0) {
					val kind = tokens.drop(index + 1).map { it.text.trim() }
						.firstOrNull { it.isNotEmpty() && it !in visibilities }
					
					return if (kind == "impl") header else tokens.take(index).joinToString("") { it.text }.trim()
				}
				
				else -> {}
			}
		}
		
		return header
	}
}
