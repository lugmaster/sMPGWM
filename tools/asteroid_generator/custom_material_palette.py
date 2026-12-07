"""Keep custom attachment shades separate from the asteroid appearance palette."""

from pathlib import Path

import numpy as np
from PIL import Image


def render_material_masks(scene, asteroid, props, custom_props, output_dir, frame_count):
    import bpy

    directory = Path(output_dir)
    directory.mkdir(parents=True, exist_ok=True)
    layer = bpy.context.view_layer
    objects = [asteroid, *props]
    colors = [(obj, tuple(obj.color)) for obj in objects]
    saved = (layer.material_override, scene.render.filepath, scene.render.use_compositing,
             scene.view_settings.view_transform, scene.view_settings.look,
             scene.view_settings.exposure, scene.view_settings.gamma)
    mask_material = bpy.data.materials.new('Workshop_CustomColorMask')
    mask_material.use_nodes = True
    nodes = mask_material.node_tree.nodes
    nodes.clear()
    info = nodes.new('ShaderNodeObjectInfo')
    emission = nodes.new('ShaderNodeEmission')
    output = nodes.new('ShaderNodeOutputMaterial')
    links = mask_material.node_tree.links
    links.new(info.outputs['Color'], emission.inputs['Color'])
    links.new(emission.outputs[0], output.inputs['Surface'])
    try:
        for obj in objects:
            obj.color = (1, 1, 1, 1) if obj in custom_props else (0, 0, 0, 1)
        layer.material_override = mask_material
        scene.render.filepath = str(directory / 'mask_')
        scene.render.use_compositing = False
        scene.view_settings.view_transform = 'Standard'
        scene.view_settings.look = 'None'
        scene.view_settings.exposure = 0
        scene.view_settings.gamma = 1
        bpy.ops.render.render(animation=True)
        masks = []
        for index in range(frame_count):
            with Image.open(directory / f'mask_{index:04d}.png') as image:
                data = np.asarray(image.convert('RGBA'))
                masks.append(Image.fromarray(np.where((data[..., 0] > 127) & (data[..., 3] > 127), 255, 0).astype(np.uint8)))
        return masks
    finally:
        for obj, color in colors:
            obj.color = color
        (layer.material_override, scene.render.filepath, scene.render.use_compositing,
         scene.view_settings.view_transform, scene.view_settings.look,
         scene.view_settings.exposure, scene.view_settings.gamma) = saved
        bpy.data.materials.remove(mask_material)


def preserve_material_colors(frames, masks, index_image):
    """Use one eight-color attachment palette across the complete rotation."""
    samples = []
    selections = []
    for frame, mask in zip(frames, masks):
        data = np.asarray(frame)
        selected = (np.asarray(mask) > 0) & (data[..., 3] > 127)
        selections.append(selected)
        samples.append(data[..., :3][selected])
    if not any(len(sample) for sample in samples):
        return [index_image(frame, True) for frame in frames]
    pixels = np.concatenate(samples).reshape(1, -1, 3)
    palette = Image.fromarray(pixels).quantize(colors=8, method=Image.Quantize.MEDIANCUT,
                                            dither=Image.Dither.NONE)
    results = []
    for frame, selected in zip(frames, selections):
        result = np.array(index_image(frame, True))
        custom = np.asarray(frame.convert('RGB').quantize(palette=palette, dither=Image.Dither.NONE).convert('RGB'))
        result[..., :3][selected] = custom[selected]
        results.append(Image.fromarray(result))
    return results


def trim_material_mask(frame, mask, trim_edges):
    alpha = np.asarray(frame)[..., 3]
    for _ in range(trim_edges or 0):
        padded = np.pad(alpha, 1, mode='constant', constant_values=0)
        inside = ((padded[1:-1, 1:-1] == 255) & (padded[:-2, 1:-1] == 255)
                  & (padded[2:, 1:-1] == 255) & (padded[1:-1, :-2] == 255)
                  & (padded[1:-1, 2:] == 255))
        alpha = np.where(inside, alpha, 0)
    return Image.fromarray(np.where((np.asarray(mask) > 0) & (alpha == 255), 255, 0).astype(np.uint8))
