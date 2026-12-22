shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform vec3 glow_color;
varying vec4 tint;

void vertex() {
    tint = COLOR;
}

void fragment() {
    vec4 tracer = texture(TEXTURE, UV);
    float brightness = max(tracer.r, max(tracer.g, tracer.b));
    float glow = tracer.a;
    float core = smoothstep(0.7, 1.0, glow);
    vec3 emission = glow_color * (1.32 * glow) + vec3(0.36 * core);
    vec3 light = tracer.rgb + emission * (1.0 - 0.78 * brightness);
    float opacity = max(brightness, glow * (0.25 + 0.6 * glow));
    COLOR = vec4(light * tint.rgb, opacity) * tint.a;
}
