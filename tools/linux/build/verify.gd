extends SceneTree

func _initialize() -> void:
    var args := OS.get_cmdline_user_args()
    var result := verify(args[0], args[1])
    if not result.is_empty():
        push_error(result)
        quit(1)
        return
    print("SMPGWM_EXPORT_OK")
    quit()


func verify(dist: String, project: String) -> String:
    var files := FileAccess.get_file_as_string("res://files.txt").split("\n", false)
    if files.is_empty() or not ProjectSettings.load_resource_pack(dist.path_join("sMPGWM.pck")):
        return "Cannot read export resources."
    for source in files:
        var target := "res://" + source
        if source.ends_with(".png"):
            target += ".bytes"
        if not FileAccess.file_exists(target) or FileAccess.get_sha256(target) != FileAccess.get_sha256(project.path_join(source)):
            return "Missing or changed exported data: " + target
    print("Verified %d game data files, config and asteroid sources." % files.size())

    const MANIFEST := "res://addons/godotsteam/godotsteam.gdextension"
    if not FileAccess.file_exists(MANIFEST) or not FileAccess.get_file_as_string("res://.godot/extension_list.cfg").contains(MANIFEST):
        return "GodotSteam missing from the exported extension list."
    return ""
