package com.anixias.celvi.highlighting

import com.anixias.celvi.CelviIcons
import com.intellij.openapi.options.colors.AttributesDescriptor
import com.intellij.openapi.options.colors.ColorDescriptor
import com.intellij.openapi.options.colors.ColorSettingsPage

class CelviColorSettingsPage : ColorSettingsPage {
	private val descriptors = arrayOf(
		AttributesDescriptor("Keywords//Declarations", CelviColors.DECLARATION_KEYWORD),
		AttributesDescriptor("Keywords//Control flow", CelviColors.CONTROL_KEYWORD),
		AttributesDescriptor("Keywords//Modifiers", CelviColors.MODIFIER_KEYWORD),
		AttributesDescriptor("Keywords//Values", CelviColors.VALUE_KEYWORD),
		AttributesDescriptor("Keywords//Operators", CelviColors.OPERATOR_KEYWORD),
		AttributesDescriptor("Keywords//Built-in types", CelviColors.BUILTIN_TYPE),
		AttributesDescriptor("Literals//Number", CelviColors.NUMBER),
		AttributesDescriptor("Literals//Suffix", CelviColors.LITERAL_SUFFIX),
		AttributesDescriptor("Literals//String", CelviColors.STRING),
		AttributesDescriptor("Literals//Character", CelviColors.CHAR),
		AttributesDescriptor("Literals//Escape sequence", CelviColors.STRING_ESCAPE),
		AttributesDescriptor("Literals//Invalid escape sequence", CelviColors.INVALID_STRING_ESCAPE),
		AttributesDescriptor("Literals//Interpolation", CelviColors.INTERPOLATION),
		AttributesDescriptor("Literals//Format", CelviColors.FORMAT_SPEC),
		AttributesDescriptor("Comments//Line comment", CelviColors.LINE_COMMENT),
		AttributesDescriptor("Comments//Block comment", CelviColors.BLOCK_COMMENT),
		AttributesDescriptor("Comments//Documentation comment", CelviColors.DOC_COMMENT),
		AttributesDescriptor("Comments//Documentation tag", CelviColors.DOC_TAG),
		AttributesDescriptor("Identifier", CelviColors.IDENTIFIER),
		AttributesDescriptor("Module", CelviColors.MODULE),
		AttributesDescriptor("Label", CelviColors.LABEL),
		AttributesDescriptor("Punctuation//Braces", CelviColors.BRACES),
		AttributesDescriptor("Punctuation//Parentheses", CelviColors.PARENTHESES),
		AttributesDescriptor("Punctuation//Brackets", CelviColors.BRACKETS),
		AttributesDescriptor("Punctuation//Comma", CelviColors.COMMA),
		AttributesDescriptor("Punctuation//Dot", CelviColors.DOT),
		AttributesDescriptor("Punctuation//Colon", CelviColors.COLON),
		AttributesDescriptor("Punctuation//Arrow", CelviColors.ARROW),
		AttributesDescriptor("Punctuation//Operator", CelviColors.OPERATOR),
		AttributesDescriptor("Bad character", CelviColors.BAD_CHARACTER),
		AttributesDescriptor("Types//Own record", CelviColors.OWN_RECORD),
		AttributesDescriptor("Types//Record", CelviColors.RECORD),
		AttributesDescriptor("Types//Enum", CelviColors.ENUM),
		AttributesDescriptor("Types//Own enum", CelviColors.OWN_ENUM),
		AttributesDescriptor("Types//Trait", CelviColors.TRAIT),
		AttributesDescriptor("Types//Type parameter", CelviColors.TYPE_PARAMETER),
		AttributesDescriptor("Types//Other type", CelviColors.TYPE),
		AttributesDescriptor("Functions//Function", CelviColors.FUNCTION),
		AttributesDescriptor("Functions//Method", CelviColors.METHOD),
		AttributesDescriptor("Variables//Parameter", CelviColors.PARAMETER),
		AttributesDescriptor("Variables//Local var", CelviColors.LOCAL_VARIABLE),
		AttributesDescriptor("Variables//Local val", CelviColors.LOCAL_VALUE),
		AttributesDescriptor("Variables//Constant", CelviColors.CONSTANT),
		AttributesDescriptor("Variables//Global var", CelviColors.GLOBAL_VARIABLE),
		AttributesDescriptor("Members//Field", CelviColors.FIELD),
		AttributesDescriptor("Members//Property", CelviColors.PROPERTY),
		AttributesDescriptor("Members//Enum case", CelviColors.ENUM_CASE)
	)
	
	private val tags = mapOf(
		"own" to CelviColors.OWN_RECORD,
		"record" to CelviColors.RECORD,
		"enum" to CelviColors.ENUM,
		"ownEnum" to CelviColors.OWN_ENUM,
		"trait" to CelviColors.TRAIT,
		"typeParameter" to CelviColors.TYPE_PARAMETER,
		"function" to CelviColors.FUNCTION,
		"method" to CelviColors.METHOD,
		"parameter" to CelviColors.PARAMETER,
		"var" to CelviColors.LOCAL_VARIABLE,
		"val" to CelviColors.LOCAL_VALUE,
		"constant" to CelviColors.CONSTANT,
		"global" to CelviColors.GLOBAL_VARIABLE,
		"field" to CelviColors.FIELD,
		"property" to CelviColors.PROPERTY,
		"case" to CelviColors.ENUM_CASE,
		"declaration" to CelviColors.DECLARATION_KEYWORD,
		"modifier" to CelviColors.MODIFIER_KEYWORD,
		"module" to CelviColors.MODULE,
		"label" to CelviColors.LABEL,
		"docTag" to CelviColors.DOC_TAG
	)
	
	override fun getDisplayName() = "Celvi"
	override fun getIcon() = CelviIcons.FILE
	override fun getHighlighter() = CelviHighlighter()
	override fun getAttributeDescriptors() = descriptors
	override fun getColorDescriptors(): Array<ColorDescriptor> = ColorDescriptor.EMPTY_ARRAY
	override fun getAdditionalHighlightingTagToDescriptorMap() = tags
	
	override fun getDemoText() = """
		<declaration>mod</declaration> <module>demo</module>

		<declaration>use</declaration> <module>std</module>.<module>io</module>

		/* Shapes */
		<enum>Shape</enum>: <declaration>enum</declaration>
		{
			<case>circle</case>
			<case>square</case>
		}

		<record>Point</record>: <declaration>rec</declaration>
		{
			<field>x</field>: i32

			<method>length</method>: fun(self) -> f64 => 1.5e3

			<property>doubled</property>: get(self) -> i32 => self.<field>x</field> * 2
		}

		<record>View</record>: <declaration>rec</declaration>
		{
			<field>point</field>: imm[<record>Point</record>]
		}

		<own>Handle</own>: own <declaration>rec</declaration>
		{
			<field>id</field>: i32

			drop: <declaration>op</declaration> { }
		}

		<ownEnum>Slot</ownEnum>: own <declaration>enum</declaration>
		{
			<case>empty</case>
			<case>full</case>(<field>handle</field>: <own>Handle</own>)
		}

		<trait>Sized</trait>: <declaration>trait</declaration>
		{
			<method>size</method>: fun(self) -> usize
		}

		<global>count</global>: var i32 = 0

		// Scales a point
		/// Scales <docTag>@[</docTag>target<docTag>]</docTag> by <docTag>@[</docTag>factor<docTag>]</docTag>.
		///
		/// <docTag>@</docTag>factor How much.
		/// <docTag>@ret</docTag> <docTag>@[$</docTag>true<docTag>]</docTag> if it changed.
		<function>scale</function>[<typeParameter>T</typeParameter>: <modifier>copy</modifier> + <modifier>ext</modifier>]: <modifier>pub</modifier> fun(<parameter>target</parameter>: ptr[<record>Point</record>], <parameter>factor</parameter>: i32) -> bool
		{
			val <val>label</val> = "x = {<parameter>target</parameter>.<field>x</field>:4}\n"
			val <val>bad</val> = "\q"
			const <constant>limit</constant> = 255u8
			var <var>size</var> = sizeOf(<record>Point</record>)
			if <parameter>factor</parameter> > 0 && <parameter>target</parameter>.<method>length</method>() > 1.0
			{
				ret true
			}

			<label>outer</label>: while <var>size</var> > 8
				break <label>outer</label>

			ret false
		}
	""".trimIndent()
}

class CelpColorSettingsPage : ColorSettingsPage {
	private val descriptors = arrayOf(
		AttributesDescriptor("Setting", CelviColors.PROJECT_SETTING),
		AttributesDescriptor("Key", CelviColors.PROJECT_KEY),
		AttributesDescriptor("String", CelviColors.STRING),
		AttributesDescriptor("Number", CelviColors.NUMBER),
		AttributesDescriptor("Boolean", CelviColors.PROJECT_BOOLEAN),
		AttributesDescriptor("Comment", CelviColors.PROJECT_COMMENT),
		AttributesDescriptor("Equals", CelviColors.PROJECT_EQUALS)
	)
	
	override fun getDisplayName() = "Celvi Project"
	override fun getIcon() = CelviIcons.PROJECT
	override fun getHighlighter() = CelpHighlighter()
	override fun getAttributeDescriptors() = descriptors
	override fun getColorDescriptors(): Array<ColorDescriptor> = ColorDescriptor.EMPTY_ARRAY
	override fun getAdditionalHighlightingTagToDescriptorMap() = mapOf("setting" to CelviColors.PROJECT_SETTING)
	
	override fun getDemoText() = """
		# Game project
		<setting>OutputType</setting> = "Executable"
		<setting>Referenceable</setting> = false
		<setting>Imports</setting> = ["std.io"]
		
		[[<setting>ProjectReferences</setting>]]
		<setting>Path</setting> = "../Engine/engine.celp"
		<setting>Alias</setting> = "engine"
		
		[<setting>When</setting>."debug"]
		<setting>Flags</setting> = { trace = true }
	""".trimIndent()
}
