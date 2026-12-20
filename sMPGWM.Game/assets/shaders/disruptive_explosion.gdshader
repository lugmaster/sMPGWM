shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform sampler2D vapor : repeat_enable, filter_linear;
// Age in seconds, blast flag and phase. A blast quad spans 2.4 times the gameplay radius.
instance uniform vec3 storm;

float field(vec2 p) {
    return texture(vapor, p).r;
}

// Interpolate between bolt tips around the circle, including the last-to-first segment.
float arc_offset(float angle, float count, float seed) {
    float index = angle * count;
    float i = floor(index);
    float a = field(vec2(mod(i, count) * 0.271, seed));
    float b = field(vec2(mod(i + 1.0, count) * 0.271, seed));
    return mix(a, b, fract(index)) - 0.5;
}

void fragment() {
    float age = storm.x;
    bool blast = storm.y > 0.5;
    vec2 p = (UV - 0.5) * 2.4;
    float r = length(p);
    vec2 flow = p * (blast ? 0.30 : 0.23) + vec2(storm.z, age * 0.20);
    float curl = field(flow + vec2(0.0, age * 0.2));
    float wisps = field(flow.yx * 1.5 + curl * 0.057 + vec2(age * 0.1, 0.0));
    float density = 0.62 * curl + 0.38 * wisps;
    float fade = 1.0 - smoothstep(blast ? 0.32 : 0.21, blast ? 1.0 : 0.64, age);
    vec3 light;
    float opacity;

    if (blast) {
        float front = 1.0 - pow(max(0.0, 1.0 - age / 0.24), 3.0);
        float distance_to_front = r - front;
        float mist = smoothstep(0.27, 0.74, density)
            * (1.0 - smoothstep(-0.2, 0.14, distance_to_front + 0.4 * (0.5 - density)))
            * (0.24 + 0.76 * smoothstep(0.0, 0.75, r));
        float glow = exp2(-54.0 * distance_to_front * distance_to_front);
        float flash = exp2(-9.0 * r * r - 21.0 * age);
        light = vec3(0.12, 0.29, 0.49) * mist + vec3(0.02, 0.16, 0.42) * glow
              + vec3(1.0, 1.48, 1.68) * flash;
        opacity = 0.25 * mist + 0.19 * glow + flash;
        if (abs(distance_to_front) < 0.18) {
            float angle = 0.5 + atan(p.y, p.x) / TAU;
            float seed = storm.z + floor(age * 16.0) * 0.73;
            float kink = arc_offset(angle, 84.0, seed) * 0.19
                       + arc_offset(angle, 232.0, seed + 0.37) * 0.08;
            float branch = arc_offset(angle, 120.0, seed + 0.67) * 0.29;
            float bolt = min(abs(distance_to_front + kink),
                abs(distance_to_front + branch - kink * 0.42) * 1.9);
            float core = 1.0 - smoothstep(0.002, 0.013, bolt);
            float bloom = exp2(-1330.0 * bolt * bolt);
            light += (vec3(0.74, 0.92, 1.0) * core + vec3(0.04, 0.41, 0.93) * bloom)
                * (0.55 + wisps);
            opacity += 0.63 * core + 0.23 * bloom;
        }
    } else {
        float cloud = smoothstep(0.15, 0.65, density)
            * (1.0 - smoothstep(0.55, 1.1, r + (0.5 - density) * 0.78));
        float pulse = 0.5 + 0.5 * cos(age * 49.0 + storm.z);
        float light_inside = exp2(-4.0 * r * r) * (0.33 + pulse * 0.67);
        light = mix(vec3(0.023, 0.045, 0.14), vec3(0.27, 0.49, 0.76), density * density) * cloud
            + vec3(0.1, 0.49, 0.94) * light_inside * (0.45 + density);
        opacity = 0.83 * cloud + 0.32 * light_inside;
    }
    COLOR = vec4(light, min(opacity, 1.0)) * fade * (1.0 - smoothstep(1.11, 1.20, r));
}
