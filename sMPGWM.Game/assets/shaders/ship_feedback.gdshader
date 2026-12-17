shader_type canvas_item;

instance uniform bool hovered = false;
instance uniform float hit_flash = 0.0;

varying float visibility;

void vertex() {
    visibility = COLOR.a;
    if (hovered) {
        // Include one texel beyond each edge, even for tightly cropped ships.
        vec2 margin = UV * 2.0 - 1.0;
        VERTEX += margin;
        UV += margin * TEXTURE_PIXEL_SIZE;
    }
}

void fragment() {
    vec4 hull = COLOR;
    hull.rgb = mix(hull.rgb, vec3(1.0), hit_flash);
    if (hovered) {
        if (any(lessThan(UV, vec2(0.0))) || any(greaterThan(UV, vec2(1.0)))) {
            hull.a = 0.0;
        }
        if (hull.a < visibility) {
            float edge = 0.0;
            for (int y = -1; y <= 1; y++) {
                for (int x = -1; x <= 1; x++) {
                    if (x != 0 || y != 0) {
                        vec2 offset = vec2(float(x), float(y)) * TEXTURE_PIXEL_SIZE;
                        edge = max(edge, texture(TEXTURE, UV + offset).a);
                    }
                }
            }
            edge *= visibility;
            if (edge > hull.a) {
                hull.rgb = mix(vec3(1.0), hull.rgb, hull.a / edge);
                hull.a = edge;
            }
        }
    }
    COLOR = hull;
}
