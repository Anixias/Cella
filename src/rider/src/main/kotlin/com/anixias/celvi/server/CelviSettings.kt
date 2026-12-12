package com.anixias.celvi.server

import com.intellij.openapi.components.BaseState
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.SimplePersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.components.service
import com.intellij.openapi.fileChooser.FileChooserDescriptorFactory
import com.intellij.openapi.options.BoundConfigurable
import com.intellij.openapi.project.ProjectManager
import com.intellij.ui.dsl.builder.AlignX
import com.intellij.ui.dsl.builder.bindText
import com.intellij.ui.dsl.builder.panel

@Service(Service.Level.APP)
@State(name = "CelviSettings", storages = [Storage("celvi.xml")])
class CelviSettings : SimplePersistentStateComponent<CelviSettings.Options>(Options()) {
	class Options : BaseState() {
		var serverPath by string()
		var celviPath by string()
	}
	
	companion object {
		val instance: CelviSettings
			get() = service()
	}
}

class CelviConfigurable : BoundConfigurable("Celvi") {
	override fun createPanel() = panel {
		val options = CelviSettings.instance.state
		row("Celvi:") {
			textFieldWithBrowseButton(FileChooserDescriptorFactory.createSingleFileNoJarsDescriptor())
				.bindText({ options.celviPath.orEmpty() }, { options.celviPath = it.ifBlank { null } })
				.align(AlignX.FILL)
		}
		row("Language server:") {
			textFieldWithBrowseButton(FileChooserDescriptorFactory.createSingleFileNoJarsDescriptor())
				.bindText({ options.serverPath.orEmpty() }, { options.serverPath = it.ifBlank { null } })
				.align(AlignX.FILL)
		}
	}
	
	override fun apply() {
		super.apply()
		for (project in ProjectManager.getInstance().openProjects)
			CelviServer.get(project).restart()
	}
}
