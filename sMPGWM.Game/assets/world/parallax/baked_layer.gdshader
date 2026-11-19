shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

// Interior UVs exclude the globally sampled filtering gutter.
uniform vec2 sample_region;

void fragment() {
    COLOR = texture(TEXTURE, vec2(sample_region.x) + UV * sample_region.y);
}
