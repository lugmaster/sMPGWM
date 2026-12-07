"""Render a fixed source-library silhouette independently of material settings."""

from contextlib import contextmanager


@contextmanager
def opaque_reference_render(scene):
    import bpy

    layer = bpy.context.view_layer
    saved = layer.material_override, scene.render.use_compositing
    material = bpy.data.materials.new('Workshop_ReferenceSilhouette')
    material.use_nodes = True
    nodes = material.node_tree.nodes
    nodes.clear()
    emission = nodes.new('ShaderNodeEmission')
    emission.inputs['Color'].default_value = (1, 1, 1, 1)
    output = nodes.new('ShaderNodeOutputMaterial')
    material.node_tree.links.new(emission.outputs[0], output.inputs['Surface'])
    try:
        layer.material_override = material
        scene.render.use_compositing = False
        yield
    finally:
        layer.material_override, scene.render.use_compositing = saved
        bpy.data.materials.remove(material)
