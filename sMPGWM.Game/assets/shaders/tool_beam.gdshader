shader_type canvas_item;
render_mode unshaded, blend_add;

uniform float phase : hint_range(0.0, 1.0) = 0.0;

void vertex() {
    UV = vec2(VERTEX.x, (VERTEX.y + 6.0) / 12.0);
}

void fragment() {
    float distance_from_core = abs(UV.y - 0.5) * 2.0;
    float glow = exp(-distance_from_core * distance_from_core * 6.0);
    float core = exp(-distance_from_core * distance_from_core * 180.0);
    float envelope = smoothstep(0.0, 0.06, phase) * (1.0 - smoothstep(0.5, 1.0, phase));
    float ends = smoothstep(0.0, 0.02, UV.x) * smoothstep(0.0, 0.02, 1.0 - UV.x);
    vec3 tint = COLOR.rgb;
    COLOR = vec4(tint * glow + vec3(core), (glow * 0.6 + core * 0.4) * envelope * ends * COLOR.a);
}
