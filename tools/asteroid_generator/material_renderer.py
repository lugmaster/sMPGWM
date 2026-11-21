"""Build per-run prop material copies without changing the source Blender library."""


def linear_color(hex_color, brightness):
    channels = []
    for offset in (1, 3, 5):
        channel = int(hex_color[offset:offset + 2], 16) / 255.0
        linear = channel / 12.92 if channel <= 0.04045 else ((channel + 0.055) / 1.055) ** 2.4
        channels.append(min(1.0, linear * brightness))
    return (*channels, 1.0)


def material_for_preset(source, family, settings, cache):
    """Return the original or a cached recolored copy for one source and family."""
    if settings['use_original']:
        return source
    if source is None or not source.use_nodes or source.node_tree is None:
        raise ValueError(f'{family} has no editable shader material.')
    key = (source.as_pointer(), family)
    if key in cache:
        return cache[key]
    material = source.copy()
    material.name = f'Workshop_{family}_{source.name}'
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    shaders = [node for node in nodes if node.type == 'BSDF_PRINCIPLED']
    if not shaders:
        raise ValueError(f'{family} material has no Principled BSDF shader.')
    color = linear_color(settings['color'], settings['brightness'])
    for shader in shaders:
        base = shader.inputs['Base Color']
        if not settings.get('use_original_roughness', True):
            roughness = shader.inputs['Roughness']
            for link in list(roughness.links):
                links.remove(link)
            roughness.default_value = settings['roughness']
        if family.startswith('Ore') and base.is_linked:
            source_socket = base.links[0].from_socket
            for link in list(base.links):
                links.remove(link)
            grayscale = nodes.new('ShaderNodeRGBToBW')
            grayscale.label = 'Ore texture detail'
            ramp = nodes.new('ShaderNodeValToRGB')
            ramp.label = 'Preset ore color'
            ramp.color_ramp.elements[0].color = (*[channel * 0.15 for channel in color[:3]], 1.0)
            ramp.color_ramp.elements[1].color = color
            links.new(source_socket, grayscale.inputs['Color'])
            links.new(grayscale.outputs['Val'], ramp.inputs['Fac'])
            links.new(ramp.outputs['Color'], base)
        else:
            for link in list(base.links):
                links.remove(link)
            base.default_value = color
    cache[key] = material
    return material
