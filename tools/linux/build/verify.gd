extends SceneTree

func _initialize() -> void:
    var args := OS.get_cmdline_user_args()
    var result := verify(args[0], args[1], args[2])
    if not result.is_empty():
        push_error(result)
        quit(1)
        return
    print("SMPGWM_EXPORT_OK")
    quit()


func verify(dist: String, mode: String, project: String) -> String:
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

    # Probe the exact exported library, including the release variant under the debug editor.
    const MANIFEST := "res://addons/godotsteam/godotsteam.gdextension"
    var extension := ConfigFile.new()
    if extension.load(MANIFEST) != OK or not FileAccess.get_file_as_string("res://.godot/extension_list.cfg").contains(MANIFEST):
        return "GodotSteam missing from the exported extension list."
    var library: String = extension.get_value("libraries", "linux.%s.x86_64" % mode)
    extension.set_value("libraries", "linux.debug.x86_64", dist.path_join(library.get_file()))
    if extension.save("user://probe.gdextension") != OK or GDExtensionManager.load_extension("user://probe.gdextension") != GDExtensionManager.LOAD_STATUS_OK:
        return "Cannot load the exported GodotSteam extension."
    if not Engine.has_singleton("Steam") or not ClassDB.can_instantiate("SteamMultiplayerPeer") or not ClassDB.class_exists("SteamPacketPeer"):
        return "GodotSteam did not register its singleton and peer classes."
    for method in ["host_with_lobby", "connect_to_lobby", "get_steam_id_for_peer_id", "get_peer_id_for_steam_id"]:
        if not ClassDB.class_has_method("SteamMultiplayerPeer", method):
            return "SteamMultiplayerPeer missing method " + method
    print("Verified GodotSteam and multiplayer peer registration.")
    return ""
