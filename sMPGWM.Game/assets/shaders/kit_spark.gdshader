shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

varying vec4 tint;

void vertex() {
    tint = COLOR;
}

void fragment() {
    float light = texture(TEXTURE, UV).r;
    float core = smoothstep(0.82, 1.0, light);
    vec3 glow = tint.rgb * light + vec3(0.42 * core);
    COLOR = vec4(glow, light * (0.32 + 0.59 * light)) * tint.a;
}
