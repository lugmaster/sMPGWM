extends SceneTree

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var exporter = load("res://ArtBoardExporter.cs").new()
	root.add_child(exporter)
